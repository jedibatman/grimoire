## Context

`migrate-catalog-ingestion-operations` is umbrella child 5.2 (`openspec/changes/modernize-grimoire-platform/`, Decision 2, Decision 10, gate G7, and task 5.2). It builds on the archived `bootstrap-dotnet-platform`, `establish-dotnet-identity`, and `migrate-catalog-read-api` children.

**What exists today:**

- **Target catalog reads:**
  - **Where reads come from:** every catalog read, browser and `/api/v1`, goes through `LegacyCatalogDbContext` on the separate, hardened, read-only legacy connection (`ConnectionStrings:LegacyCatalog`).
  - **Shape check:** reads are enabled only after `inspect-legacy` records a v2 verification in `grimoire_platform.legacy_catalog_verifications`. The v2 manifest is a *superset read* fingerprint: 56 read columns across four tables, three indexes, one foreign key, two extensions, and the reader's privileges.
  - **Catalog states:** `absent` (no legacy connection), `incompatible`, `not_ready`, and `available`. A clean stack reports `absent`.
  - **Symbology:** an embedded `symbology.v1.json` that a test pins byte-equal to `src/priv/catalog/mtg/symbology_seed.json`.
- **Target persistence:**
  - `migrate` runs under one advisory lock. In order: the guard, read-only preflights, platform migrations, feature steps ordered by `TargetMigrationStepOrder`, web-role grants, and a post-grant fact check that rolls back every grant on any violation.
  - `TargetAdoptedTable` registrations decide which `public` tables the web role may touch. The marker records one `manifest_version`, owned by the identity shape.
  - The identity manifest is *exact*: an adopted shape that differs fails. A shape change belongs to the child that owns it, as "the next manifest version and a versioned upgrade step in `migrate` … in one transaction" (identity design).
- **Target runtime:**
  - **Processes:** one process per mode: `web`, `migrate`, `inspect-legacy`, `inspect-legacy-identity`, and `promote-admin`. There is no worker mode and no job store.
  - **Background work:** `AccountsPruningService` shows the gated background pattern: wait for the readiness gate, then work on a `TimeProvider` timer.
  - **Diagnostic event ranges:** 1000 requests, 1100 lifecycle, 1200 platform migration, 1300 legacy inspection, 1400s Accounts, and 1900 process failure.
- **Accounts:**
  - `InternalAdministrator` resolves the persisted user and requires administrator status, independently of tier and scopes.
  - `/api/v1` denials write the administrator-required envelope, and `/app-api` denials answer `403` Problem Details.
  - The browser session status carries no administrator flag, and no administrator route exists.
- **Phoenix reference** (frozen):
  - **Import, seed, pricing and symbology:** `src/lib/grimoire/catalog.ex` and `src/lib/grimoire/catalog/{import,dataset,scryfall,pricing_refresh,seed_builder,symbology,set_family}.ex`.
  - **Signals:** `refresh_signals.ex` and `refresh_signal_evaluation.ex`.
  - **Jobs and audits:** `src/lib/grimoire/operations.ex` and `operations/{job_summary.ex,workers/**}`.
  - **CLI:** `src/lib/mix/tasks/catalog.{bootstrap,sync,seed.refresh}.ex`.
  - **Admin API:** `POST /api/v1/admin/catalog/mtg/import`.
  - **Console:** `src/lib/grimoire_web/live/admin_live/{index,show}.ex`, in `live_session :require_admin_user`.
  - **Oban:**
    - **Queues:** `catalog_refresh` (concurrency 1), `pricing_refresh` (2), and `catalog_signal` (1).
    - **Retries and timeout:** five attempts, a one-hour timeout, and default backoff.
    - **Incomplete-state uniqueness:** by source kind, by `from_file`, and global.
    - **Cron and pruning:** UTC cron (`@weekly` snapshot, `@daily` signal and pricing) and a seven-day pruner.
    - **Audit links:** three audit tables link to `oban_jobs` by `ON DELETE SET NULL` foreign keys.
- **Identity handoff owned here** (umbrella task 5.2): the target administrator browser route and its denial of non-administrators (baseline scenario "Open an administrator feature as a non-administrator"), using `InternalAdministrator`.
- **Catalog handoffs owned here** (umbrella task 5.2):
  - adopt or create the catalog tables using the v2 manifest as the starting point;
  - switch catalog reads onto them;
  - add the indexes the read evidence calls for, where the archived design records the accepted browse-page-1 miss and the sequential scans of `catalog_oracle_cards`;
  - refresh the symbology copy.
- **Scenarios handed over:** thirteen ingestion-only `catalog-management` scenarios (seven "Full Default-Cards Dataset Selection" and six "Reproducible Local Catalog Seed"; the archived read change counted five) and the administrator import operation in "Enumerate the public REST operations".

**Discovery.** Four read-only lanes ran on 2026-11-18: the Phoenix ingestion behavior map, the target substrate, the scheduler evaluation for gate G7, and the planning conventions. Their reports drive the decisions below and were not committed.

## Goals / Non-Goals

**Goals:**

- Move catalog ingestion, pricing, refresh signals, durable jobs, the administrator import endpoint, and the operator console onto the target, matching the normative specs and Phoenix's observed behavior, with every intentional difference named.
- Make the catalog tables target-owned, through a creation path and an adoption path, and serve every read from them.
- Choose and prove the scheduler (G7). Prove atomic intent, retry and reconciliation, failure injection, a full import, and developer recovery on isolated target data.
- Close the identity and catalog handoffs.

**Non-Goals:**

- **Product access, usage, and analytics-snapshot work:** the console's product-access and usage sections, and analytics-snapshot jobs and their diagnostics. These belong to `migrate-analytics`, which registers its own job kinds on the Operations seam built here.
- **Collection and deck tables:** they and their foreign keys into the catalog belong to `migrate-collection` and `migrate-decks-and-import`, which must re-prove catalog replacement against their rows.
- **The preserved canonical database:** adopting it, its retained `oban_jobs` history, and retiring the Phoenix seed location belong to `cut-over-and-retire-phoenix`.
- **The committed seed bundle:** rewriting it. It sits under the frozen Phoenix `src/priv` tree, and the target reads it unchanged.
- **Any preserved-database access:** reading or writing the preserved database, or adding indexes to it.
- **Continuous push updates on the console.** The baseline promises none.

## Decisions

### 1. Capabilities, handoffs, and runtime scope

This child modifies the four capabilities the umbrella assigns (`catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, and `delivery-and-operability`) and also `public-api`, `vue-frontend-application`, and `identity-and-access`:

- **Why `public-api`:** the administrator import contract already lives there, and the target adds three things to it: the job identity it returns, server-local path confinement, and a documented summary that matches the response. Phoenix documents a narrower schema than it serves.
- **Why `vue-frontend-application`:** the administrator console is a new application route group with its own experience, denial redirect, and bundle budget.
- **Why `identity-and-access`:** "Target Adopted Identity Persistence" names the legacy catalog connection in the guard's same-database refusal. With that connection removed, the clause narrows to the identity inspection connection, and the writing one-shot scenario swaps the retired catalog inspection mode for `catalog-bootstrap`, `catalog-sync`, and `jobs`; nothing else in the requirement changes. The administrator scenarios "Open an administrator feature as a non-administrator" and "Use an administrator scope without the role" are already stack-neutral. This child proves them on the target, and the scenario map lists them.
- **Why the session flag needs no identity delta:** `isAdministrator` on the browser session status is a transport field of the generated `/app-api` contract, not a new identity rule. The baseline `modern-dotnet-platform` scenario "Read the current user from another feature" already covers reading administrator status through the current-user contract.
- **Umbrella edits (orchestrator decision, 2026-11-18):**
  - the Decision 2 row and task 5.2 gain `public-api`, `vue-frontend-application`, and `identity-and-access`;
  - Decision 10 and the G7 row record the owner's scheduler choice (Decision 2 below);
  - the handoffs below are appended to tasks 5.3, 5.4, 5.5, and 6.2.
- **Scoped to the target:** every target-only behavior is written "on the target application", so the frozen Phoenix reference stays conformant. Baseline ingestion and operations requirements are stack-neutral and stay as written. The target proves them, and the deltas add target requirements beside them rather than rewriting them.

Handoffs, appended to the umbrella in the planning commit:

| To | Handoff |
| --- | --- |
| `migrate-analytics` (5.4) | the console's product-access controls and usage summaries, and the analytics-snapshot diagnostic section, plugged into the `/admin` console built here; analytics-snapshot jobs registered as Operations job kinds; valuation freshness (catalog and pricing freshness are owned here); the product-access and usage parts of the baseline scenario "Internal administrator opens the operator console", and the product-event and analytics-snapshot sources of the baseline scenario "Diagnostic source fails" |
| `migrate-collection` (5.3) and `migrate-decks-and-import` (5.5) | declare their foreign keys into `catalog_prints` and `catalog_oracle_cards` with the Phoenix actions: `cards.catalog_print_id`, `deck_entries.catalog_print_id`, and `deck_commanders.catalog_print_id` set null, while `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` cascade; 5.5 also declares `mtg_banlist_entries.oracle_card_id` with `ON DELETE SET NULL`. Re-prove catalog replacement against their rows |
| `cut-over-and-retire-phoenix` (6.2) | adopt the canonical catalog and audit tables through this child's adoption path, which requires the migration role to own the six catalog tables (Decision 3, `ownership` refusal); decide the fate of the canonical `oban_jobs` table and the `oban_job_id`/`snapshot_job_id` columns; expect one forced snapshot reimport (Decision 10, set digest); and move the committed seed bundle out of `src/priv` |

### 2. Scheduler selection (gate G7)

The Repository Owner chose **Quartz.NET 4.7** on 2026-11-18, after the evaluation lane compared Hangfire.PostgreSql, Quartz.NET, and an app-owned job table:

- **Hangfire.PostgreSql was rejected.** It is LGPL and compiled against Npgsql 6. It pulls in Newtonsoft.Json and has an open concurrency regression. Atomic intent would need an ambient `TransactionScope` plus a custom connection factory sharing EF's data source.
- **Quartz.NET 4.7.3 was chosen.** It is Apache-2.0, ships a `net10.0` asset that runs on .NET 11, and takes no Npgsql dependency. It offers `scheduler.EnlistTransaction` with `AcceptEnlistedTransactions`, clustered locking, `RequestsRecovery`, cron triggers with time zones and misfire instructions, and DDL scripts that the migration role can apply.
- **The app-owned table is the fallback.** Its job record (Decision 5) already exists in this design, so falling back means removing Quartz, not redesigning.

**G7 closes in two stages.** Slice 2's entry spike must pass every check below on PostgreSQL 16 with the pinned packages; the umbrella G7 row then records "chosen 2026-11-18; spike passed" and stays pending. G7 closes only after Slice 3's in-process failure-injection suite (Decision 14, task 3.7) passes, because that suite covers what the umbrella G7 row requires: retries, timeouts, cancellation, uniqueness, stale recovery, and single schedule ownership.

| Check | Pass condition |
| --- | --- |
| Restore | the Quartz 4.7.3 package restores and builds with `TreatWarningsAsErrors` and NuGet audit, with central pins only |
| Schema | the migration role applies the 4.7.3 PostgreSQL scripts in `grimoire_operations` with prefix `qrtz_`; the web role holds `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables and no `TRUNCATE`, `REFERENCES`, or `TRIGGER`; Quartz runs with `SchemaProvisioning = Validate` |
| Enlistment | a trigger scheduled through `EnlistTransaction` on the caller's EF transaction disappears on rollback and persists on commit, on the same backend process (`pg_backend_pid()` equality) |
| Lock hold | scheduling inside a one-second business transaction blocks no unrelated trigger acquisition beyond that transaction |
| Roles | an unstarted web scheduler schedules but never executes; one started worker executes each trigger once |
| Recovery | a worker killed mid-execution re-fires a `RequestsRecovery` job on restart; a graceful stop with `ShutdownJobInterruption = Always` makes the runner write nothing and rethrow `OperationCanceledException`, so Quartz stores the recovery firing, and the next start's recovering fire records `worker stopped during attempt N`; the runner's own one-hour timeout instead records an ordinary attempt failure |
| Cron | UTC cron triggers with `DoNothing` misfire skip missed occurrences and fire the next one correctly |

If any spike check fails, work stops before Slice 3, and the orchestrator returns to the owner with the failure and the app-owned fallback. If the Slice 3 suite cannot pass on Quartz, the same stop applies before Slice 4.

**Spike result (2026-11-18): every check passed** on `postgres:16.14-alpine` through Testcontainers, in `tests/Grimoire.Server.IntegrationTests/Operations/`:

| Check | Evidence |
| --- | --- |
| Restore | `Quartz` 4.7.3 restores and builds with zero warnings under the audit policy. A drift test pins the migration's 30 statements to the package's embedded `create_postgres.sql`. The three companion packages are empty since 4.0 and are not referenced. |
| Schema | `migrate` creates the 15 `qrtz_` tables owned by the migration role. The web role holds exactly `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `jobs` and every `qrtz_` table, and each `TRUNCATE`, `REFERENCES`, `TRIGGER`, or `CREATE` violation fails `migrate` and rolls the grants back. A web-role scheduler with `SchemaProvisioning.Validate` starts and changes nothing; with `qrtz_locks` dropped it refuses to start and recreates nothing. |
| Enlistment | The transaction begins on an `OperationsDbContext` with the production options and interceptor, saves a `jobs` row, and passes `GetDbTransaction()` to `EnlistTransaction`. The trigger, job-detail, and business rows all carry `xmin` equal to `pg_current_xact_id()`, which `pg_stat_activity` shows on the context's `pg_backend_pid()`, and they stay invisible to other sessions until commit. Commit keeps all three rows; rollback leaves none. |
| Lock hold | The unrelated serial job, due during a held enlisted transaction, is asserted to run no earlier than the commit request and within 1 second of the commit. Three runs observed it due 437–480 ms into the hold and running 21–37 ms after commit. |
| Roles | An unstarted scheduler stays `Created` and runs nothing in 4 seconds with 5 triggers stored. The started worker runs each trigger exactly once. |
| Recovery | A child scheduler process killed with `SIGKILL` mid-attempt is re-fired by the surviving node with `Recovering` set, recording `worker stopped during attempt 1`. Before the kill, the stored `fire_instance_id` equals the executing `qrtz_fired_triggers.entry_id`, which Decision 6's reconciler relies on. A graceful stop under `ShutdownJobInterruption.Always` writes nothing, rethrows, and stores one recovery trigger, and the next start records the same message. The runner's own timeout (shortened for the test) records `attempt timed out` as an ordinary failure with no recovery fire. |
| Cron | A UTC `0/5` cron trigger with `CronTriggerMisfireInstruction.DoNothing` fired no missed occurrence while its node was down for 11 seconds, and the next node fired the next occurrence on its due time (asserted within −50 ms to 1.5 s; three runs observed 10–15 ms late). |
| Extensions | The non-superuser migration role installs and owns `pg_trgm` and `fuzzystrmatch` in `public` on Testcontainers (a test) and on the Compose target cluster (a rolled-back manual check on PostgreSQL 16.14). |

**Lock hold constrains every later enlisted write.** An enlisted `ScheduleJob` holds Quartz's `TRIGGER_ACCESS` row lock until the business transaction ends. Until then it stalls firing rounds for every `[DisallowConcurrentExecution]` job (every queue runner), every other schedule or unschedule call, misfire handling, and cluster recovery. So every enlisted transaction (the enqueuer, retry scheduling, `IJobRecovery`, and the reconciler) MUST schedule as its last statement before commit, take app rows before `TRIGGER_ACCESS`, and never hold the lock across long work. A signal evaluation therefore does its fetching and comparison before its final transaction; that transaction writes the evaluation row, enqueues the refresh (Decision 9's atomicity rule), and schedules last. The import finalize enqueues nothing. Decision 14's case 21 enforces both halves: nothing takes the lock before the schedule, and no business command follows it.

**API notes from the spike:** cron misfire is `WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing)`; an unstarted scheduler reports `SchedulerStatus.Created`; existence checks use `Exists(TriggerKey)`. `Validate` checks only the core tables, so the optional history tables are created and granted but not validated. EF's automatic savepoint gives rows written by `SaveChanges` a subtransaction id; it still commits or rolls back with its parent, so production keeps savepoints on.

### 3. Target-owned catalog shape

**Manifest v3.** One exact catalog shape manifest (`CatalogShape.v3.json`) under `Features/Catalog/Internal/Persistence/` replaces the v2 read fingerprint. It covers six tables with every Phoenix column, type, nullability, default, primary key, foreign key, check, and index:

- `catalog_imports`
- `catalog_sets`
- `catalog_oracle_cards`
- `catalog_prints`
- `catalog_pricing_refreshes`
- `catalog_refresh_signal_evaluations`

It also requires `pg_trgm` and `fuzzystrmatch` in `public`. The target adds three things on top of the Phoenix shape:

- a nullable `target_job_id bigint` on `catalog_imports` and `catalog_pricing_refreshes`, and `target_snapshot_job_id bigint` on `catalog_refresh_signal_evaluations`, each referencing `grimoire_operations.jobs(id) ON DELETE SET NULL`, with an index each;
- the read indexes that Decision 13 admits;
- nothing else. The Phoenix columns `oban_job_id` and `snapshot_job_id` stay as historical values the target never writes.

The three `oban_jobs` foreign keys are the manifest's only optional element. They must be present, with `ON DELETE SET NULL`, exactly when `public.oban_jobs` exists (an adopted database), and absent otherwise.

**Create, adopt, and upgrade.** A `CatalogShapeStep` (`ITargetMigrationStep`, order 700, after identity at 300 and the Operations migrations at 650) does one of three things:

- **Create:** on a database with none of the six tables, it creates the v3 shape, installs the extensions, and stamps origin `created`. This holds for a created database (Create intent on this run, or marker origin `created`) and equally for an adopted database that has no catalog tables, so identity-only adoption fixtures keep working. When `public.oban_jobs` exists there, the create path also adds the three optional `oban_jobs` foreign keys.
- **Upgrade:** on an `adopted` database whose six tables match the Phoenix shape (v3 minus the target additions), it applies the additions in one transaction.
- **Verify:** otherwise it verifies v3 exactly.

Only a partial table set, or a full set matching neither form, refuses with the object class and touches nothing. The exact check covers only the objects the six tables declare themselves. Foreign keys that other tables declare into them, such as Phoenix's `cards` and `deck_*` keys on a Phoenix-migrated database, are not part of the catalog shape.

**Order and preflight.** The step runs under the existing advisory lock, after platform migrations (including `target_shape_versions`) and the Operations step (650), and before grants. Its preflight is read-only and runs with the other preflights. It tolerates a missing `target_shape_versions` table and a missing `grimoire_operations` schema on a first run. When existing tables are found, it requires the migration role to own all six; and whenever `public.oban_jobs` exists and the step will add or keep the `oban_jobs` foreign keys, it requires the migration role to own `oban_jobs` or hold `REFERENCES` on it. Either failure refuses with the object class `ownership`. On an Adopt run, every catalog refusal happens in preflight, before identity stamps the marker at 300. Creation and upgrade are proven against a clean database and against a database built by Phoenix's own migrations, which `mix ecto.migrate` runs as the non-superuser migration role (not `postgres`) on a disposable cluster, so the role owns the tables it later upgrades.

**Shape versions.** A platform migration adds `grimoire_platform.target_shape_versions (shape text primary key, manifest_version text, origin text, stamped_at timestamptz)`, and the catalog step stamps the row `catalog` with origin `created` (the step created the tables) or `upgraded` (it upgraded an adopted Phoenix shape). A verify run keeps the existing row's origin. If a verify run finds the v3 shape but no row (an interrupted earlier run or a restore), it stamps `created` on a created database and `upgraded` on an adopted one, since an adopted database's v3 tables most often come from the upgrade path. Only the migration role writes it: the grants explicitly `REVOKE INSERT, UPDATE, DELETE` on it from the web role, which may only `SELECT` it. The identity shape keeps its marker column unchanged, so no identity code moves. Catalog writes and reads require two conditions:

- the marker matches the current server and database, as `AGENTS.md` requires;
- the `catalog` row names the current manifest version.

**Grants and facts.** The six tables become `TargetAdoptedTable` registrations. The web role, which both `web` and `worker` use, gets `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on them, and `TEMPORARY` on the target database for import staging. The fact check is extended to require those privileges and to forbid the web role:

- any DDL on `public` or `grimoire_operations`;
- on the `qrtz_` tables, anything beyond `SELECT`, `INSERT`, `UPDATE`, and `DELETE` (no `TRUNCATE`, `REFERENCES`, or `TRIGGER`);
- any write on `target_shape_versions`;
- `TRUNCATE` anywhere.

Slice 2 adds the `grimoire_operations` grants and fact entries (`jobs` and the `qrtz_` tables); Slice 3 adds the catalog ones.

**Extensions.** Extensions are per database. `pg_trgm` and `fuzzystrmatch` are trusted in PostgreSQL 16. The migration role, as database owner, installs them in `public` unless the database already has them. The entry spike confirms this on the Compose and Testcontainers clusters. If it fails there, the init script installs them as the superuser at cluster creation instead, and the step only verifies them.

### 4. Read switch and catalog states

- **One context:** `CatalogDbContext` (under `Features/Catalog/Internal/Persistence`) maps the six tables on the target platform connection, with the gate-aware interceptor and `ExcludeFromMigrations`. `CatalogReadService`, the observation probe, readiness, and the state probe move onto it.
- **Unchanged query text:** the raw search SQL stays as it is. It already schema-qualifies extension calls.
- **Removed:**
  - `LegacyCatalogDbContext` and its factory;
  - `LegacyCatalogConnectionProvider`, `LegacyReadOnlyConnection`'s catalog use, and the v2 manifest;
  - `LegacyCatalogInspectionRunner` and the `inspect-legacy` mode and script;
  - `ConnectionStrings:LegacyCatalog`, and `legacy_catalog_verifications`, dropped by a platform migration;
  - the architecture tests that pinned the legacy boundary.
- **Kept:** the identity inspection connection and `inspect-legacy-identity`. The guard's same-database refusal now checks the identity inspection connection when one is configured.

**Catalog states** keep their four tokens, now derived from the target database:

| State | Meaning |
| --- | --- |
| `absent` | no `catalog` shape row (`migrate` has not run the catalog step) |
| `incompatible` | the row names another manifest version |
| `not_ready` | the shape is current but no decisive completed `mtg`/`scryfall`/`default_cards` import with a positive set count exists |
| `available` | otherwise |

A clean target after `migrate` reports `not_ready`. A `42501` during a read still maps to the catalog-unavailable outcome. The Vue catalog-state copy changes: `absent` and `incompatible` name `migrate`, and `not_ready` names `pnpm target:catalog-bootstrap`.

**Read fixtures.** Integration and e2e reads use a data-only v3 fixture, `tests/Fixtures/catalog/catalog.v3.data.sql`, derived from `legacy-catalog.v2.sql`. It keeps the Phoenix-derived values in derived columns, fills the remaining `NOT NULL` columns with deterministic filler, and is loaded after `migrate` by the migration role. The v2 DDL fixture is removed.

**E2e catalog-state servers.** Each state comes from the target database alone, with no legacy connection:

| Server | Database |
| --- | --- |
| `not_ready` | migrated target database with no imports |
| `available` | migrated database plus the data-only v3 fixture |
| `absent` | migrated database whose `catalog` shape-version row is deleted by fixture SQL run as the migration role |
| `incompatible` | the same row set to another manifest version |

The `accounts` servers no longer depend on `absent` meaning "no legacy connection". Administrator e2e users are seeded in harness setup through the `promote-admin` mode (or fixture SQL run as the migration role). E2e runs no worker: enqueue journeys assert the queued state, and real execution is covered by Slice 6 evidence.

### 5. Operations feature and the job record

A new `Features/Operations` owns durable execution coordination, the job record, Quartz, recovery, and retention. It contains no catalog rules. `OperationsDbContext` owns schema `grimoire_operations` through ordinary EF migrations applied by the migration role in an Operations migration step: an `ITargetMigrationStep` class in the Operations feature at order `TargetMigrationStepOrder.OperationsMigrations = 650` (a constant added to `PlatformPersistenceContracts.cs`), so they run before the catalog shape step (700) that references `grimoire_operations.jobs`. The Quartz tables live there too, created from the pinned 4.7.3 script inside an EF migration. Slice 2 lands `OperationsDbContext`, the `jobs` table, the Quartz tables, and the 650 step.

**`grimoire_operations.jobs`** is the operator-visible job. Its `id` is the integer the job summary returns.

| Column | Meaning |
| --- | --- |
| `id bigint identity` | job identity |
| `kind text` | `catalog.refresh`, `catalog.pricing_refresh`, `catalog.signal`, or `operations.prune` |
| `queue text` | `catalog_refresh`, `pricing_refresh`, `catalog_signal`, or `operations` |
| `args jsonb`, `args_version int` | small versioned payload; the handler rejects an unknown version by cancelling the job |
| `state text` | `available`, `scheduled`, `executing`, `retryable`, `completed`, `discarded`, or `cancelled` (check constraint) |
| `attempt int`, `max_attempts int` | `max_attempts` is 5 |
| `unique_key text null` | the partition key (Decision 6) |
| `errors jsonb` | array of `{attempt, at, error}`, each error bounded to 2,000 characters |
| `inserted_at`, `scheduled_at`, `attempted_at`, `completed_at`, `cancelled_at`, `discarded_at` | UTC timestamps |
| `attempted_by text null` | worker instance identifier |
| `fire_instance_id text null` | the Quartz fire instance id of the claiming fire (`IJobExecutionContext.FireInstanceId`, equal to `qrtz_fired_triggers.entry_id`), written at claim |

A partial unique index on `(queue, unique_key)` covers the incomplete states (`available`, `scheduled`, `executing`, `retryable`).

The `scheduled` state is produced only for a job inserted with a future `scheduled_at`. No producer in this change uses it; it is kept for state parity with the baseline. Retries use `retryable` with a future `scheduled_at`.

**Contracts.** Other features use these published contracts only:

- `IJobEnqueuer` enqueues on the caller's open transaction and returns the job and a conflict flag.
- `IJobHandler<TArgs>` is registered per kind.
- `IJobReader` serves summaries for the console and commands.
- `IJobRecovery` runs administrator retry and cancel (Decision 6).

**Ownership.** The console, job-detail, import, pricing, retry, and cancel endpoints are catalog operations and live in `Features/Catalog/Internal/Admin`. They call `IJobReader` and `IJobRecovery`; Catalog never touches Operations internals.

**Quartz layout:**

- One durable `JobDetail` per queue runs a single `QueuedJobRunner`, with `[DisallowConcurrentExecution]` and `RequestsRecovery`. Each queue therefore runs one job at a time. Phoenix's pricing concurrency of 2 becomes 1 (Decision 10).
- Each attempt is a simple trigger `job-{id}-{attempt}` whose job data carries the job id and the expected attempt number, starting at `scheduled_at`, with `FireNow` misfire.
- Cron triggers fire a separate enqueue job, not the per-queue runner and without `[DisallowConcurrentExecution]`, so a running import cannot delay a schedule fire past the misfire threshold.
- The store is clustered, with scheduler name `grimoire` and automatic instance ids, and runs with `SchemaProvisioning = Validate`.
- The thread pool has eight threads.
- Job data serializes through Quartz's built-in System.Text.Json serializer (`UseSystemTextJsonSerializer`).
- **Shutdown:** Quartz interrupts running jobs on shutdown (`ShutdownJobInterruption = Always`) with `RecoverFiringsCancelledByShutdown = true`. The host shutdown timeout is 25 seconds, and Compose gives `target-worker` `stop_grace_period: 30s`. The runner tells the scheduler's shutdown cancellation apart from its own one-hour timeout token: on shutdown it writes nothing and rethrows `OperationCanceledException`, so Quartz stores the recovery firing; on timeout it records an ordinary attempt failure.

**Roles:**

- **Web and command modes:** register an *unstarted* scheduler, used only to schedule inside enlisted transactions, and resolve it only after the readiness gate opens. The enlistment scope is disposed after commit. A test proves web never starts it.
- **Worker:** a new `worker` mode with its own guard policy, the same image, and Compose service `target-worker`. It waits for the readiness gate, registers the schedules (Decision 6), and starts the scheduler. It runs the readiness monitor its gate needs, and no web hosted services such as `AccountsPruningService`.
- **Topology:** exactly one worker is supported locally, consistent with G8's single-process topology. Clustering supplies Quartz's trigger locking and recovery; it is not a multi-worker claim.

### 6. Atomic intent, partitions, retries, recovery, schedules, and retention

**Atomic intent.** Enqueue runs on the caller's transaction:

1. The enqueue transaction runs at `READ COMMITTED`. `OperationsDbContext` joins the caller's connection and transaction through `UseTransaction`.
2. It inserts the job row with `ON CONFLICT (queue, unique_key) WHERE <the partial index's state predicate> DO NOTHING`. When the insert returns no row, it selects the existing incomplete job. Because that job can finish between the two statements, insert-then-select loops until one returns a row, bounded to three rounds before the enqueue fails.
3. For a new job only, it schedules the trigger through `EnlistTransaction` on the same transaction.

Business state, the job row, and the trigger commit or roll back together.

**Reconciler (belt and braces).** A hosted timer in the worker, not a Quartz job, runs at worker start and every minute. It works one job per transaction, locking the job row first and then touching Quartz:

- **Lost trigger.** For any `available`, `scheduled`, or `retryable` job, it counts every trigger and fired trigger for the job, including Quartz recovery triggers (group `RECOVERING_JOBS`, names `recover_…`). Only when there is none does it create the deterministic trigger at the job's `scheduled_at`, so creation is idempotent.
- **Stuck attempt.** An `executing` job is stuck only when the fired entry named by its `fire_instance_id` is absent from `qrtz_fired_triggers` or belongs to a scheduler instance that is not checked in. "Checked in" uses Quartz's own cluster rule: the instance's last check-in plus the larger of its check-in interval and the observer's own lag, plus 7.5 seconds, is still in the future. For this worker's own entry the attempt must also still be running in this process. A healthy attempt, including one claimed by a recovering fire, keeps a live fired entry and is never rescued, however long it runs. While a recovery trigger for the job's current attempt is pending and not in `ERROR`, the rescue waits for it. The rescue re-checks liveness under the job row lock. The five-minute grace period starts when the reconciler first observes the attempt without a live fired entry; the reconciler tracks that in memory, so it restarts with the worker. After the grace period, the reconciler records `worker stopped during attempt N` and retries or discards by the failure rules below. This rescues an attempt lost to a connection drop or an unrecovered stop, including a stuck `catalog.signal` row that would otherwise block the daily signal partition.

- **Errored trigger.** A trigger in Quartz's `ERROR` state, for an attempt or a recovery, is removed under the job row lock with event 1618, and the lost-trigger and stuck-attempt rules then recover the job.

Every phase pages by job id, so a full page of older rows can never starve a later one, and a failed phase (event 1616 names it) does not stop the other phases. The worker retries transient database errors at start with bounded backoff (event 1619) before it gives up, and durable jobs are added without replacement, so a stored definition that differs refuses the scheduler instead of being silently overwritten.

This closes any gap that enlistment or Quartz recovery does not, and failure injection proves each path.

**Partitions** (baseline "Persistent Work With Prunable Execution History"):

| Queue | `unique_key` |
| --- | --- |
| `catalog_refresh` | the normalized source kind |
| `pricing_refresh` | the confined `from_file` path, or the empty string for remote work |
| `catalog_signal` | `global` |
| `operations` (`operations.prune`) | `global` |

A conflict returns the existing job unchanged, with `conflict = true`. Its arguments are never rewritten.

**Execution:**

1. **Claim.** The runner reads the job id and expected attempt `n` from the trigger and runs `UPDATE … SET state = 'executing', attempt = attempt + 1, attempted_at = …, attempted_by = …, fire_instance_id = @fireInstanceId WHERE id = @id AND state IN ('available', 'scheduled', 'retryable') AND attempt = @n - 1`. An update that changes no row means a duplicate or stale fire, which exits quietly (recovering fires follow the recovery rule below).
2. **Guarded final writes.** Every final update is `WHERE id = @id AND state = 'executing' AND attempt = @n`. If it changes no row, the handler's business transaction rolls back. A standalone final state write (outside a handler's business transaction) retries transient database errors up to three times with backoff. A transient error inside a handler's business transaction is an ordinary attempt failure.
3. **Timeout.** Each attempt is cancelled cooperatively after one hour through `CancelAfter`. Every database command and HTTP call in a handler has its own timeout and honours the cancellation token.
4. **Success.** Where the handler has a final business transaction (import replacement, signal evaluation, prune), it marks the job `completed` inside that transaction. Otherwise it marks completion afterwards, and its domain operation is idempotent: pricing rerun on unchanged prices updates nothing.
5. **Failure.** Failure appends the bounded error, then branches:
   - with attempts left, the job becomes `retryable` with a future `scheduled_at`, and a new trigger for attempt `n + 1` is scheduled after `15 + 2^attempt` seconds plus up to 10% added jitter (Oban's default backoff);
   - otherwise the job is `discarded`.
6. **Malformed arguments or an unknown version** cancel the job with no domain audit, matching the baseline, and record the error in `errors`, as Phoenix's `{:cancel, msg}` does.

**Recovery.** One rule decides what a fire does when the claim does not apply:

- a fire that Quartz marks as recovering (`IJobExecutionContext.Recovering`) and that finds the row `executing` with the trigger's expected attempt records `worker stopped during attempt N`, then retries or discards by the failure rules;
- a non-recovering fire that finds the row `executing` exits quietly;
- a fire for a missing row exits quietly;
- a recovering fire that finds a final state does nothing.

A graceful stop interrupts the running attempt, the runner rethrows the shutdown cancellation without writing, and `RecoverFiringsCancelledByShutdown` makes Quartz re-fire it as recovering on the next start. The reconciler's stuck-attempt rescue covers every other path. Either way, automatic recovery consumes an attempt (Decision 10).

**Stale scan.** The baseline's best-effort stale scan stays as specified: on console load, it discards `catalog.refresh` and `catalog.pricing_refresh` jobs that have been `executing` for more than two hours, and fails any linked `started` audit. It is not transactional re-checking. Because each attempt is cancelled after one hour, the scan only catches an attempt whose cancellation did not take effect. If that attempt is still running, its guarded final write finds the row no longer `executing` and rolls its business transaction back.

**Administrator recovery** (`IJobRecovery`). Retry and cancel apply only to `catalog.refresh` and `catalog.pricing_refresh` jobs; any other kind answers as not found, as a missing job does. They lock the row (`FOR UPDATE`) before touching Quartz, re-check eligibility, and log the actor and outcome. A missing or ineligible job changes nothing and reports the current state.

- **Retry** applies to `retryable` or `discarded` jobs. The job becomes `available`, `max_attempts = max(max_attempts, attempt + 1)`, the discarded state is cleared, and the trigger `job-{id}-{attempt+1}` is created or replaced to fire now: a `discarded` job has none to replace, and a `retryable` job's pending backoff trigger is rescheduled rather than joined by a second one.
- **Cancel** applies to `available` or `scheduled` jobs. The job becomes `cancelled` with `cancelled_at`, and its trigger is unscheduled in the same transaction.

**Schedules.** Cron triggers run in UTC with the `DoNothing` misfire instruction, preserving the baseline promise that a stopped runtime creates no missed occurrence. `DoNothing` skips only a fire that is late by more than the 60-second misfire threshold. Each schedule fires the separate enqueue job, which enqueues through `IJobEnqueuer`, so partition reuse applies. The worker registers them idempotently at start.

| Schedule | Cron | Enqueues |
| --- | --- | --- |
| weekly snapshot | `0 0 0 ? * SUN` | `catalog.refresh` `{source_kind: snapshot, force: false}` |
| daily signal | `0 0 0 * * ?` | `catalog.signal` |
| daily pricing | `0 0 0 * * ?` | `catalog.pricing_refresh` `{force: false}` |
| daily prune | `0 30 0 * * ?` | `operations.prune` |

**Retention.** The daily prune (00:30 UTC, partition `global`) deletes `completed`, `cancelled`, and `discarded` jobs whose final timestamp (`completed_at`, `cancelled_at`, or `discarded_at`) is more than seven days old. The audit link columns are set null by their foreign keys, and the audit rows remain. Quartz deletes fired one-shot triggers itself.

### 7. Catalog ingestion engine

The import is a port of `Grimoire.Catalog.import_mtg` with the same selection, normalization, provenance, skip rules, audit lifecycle, and replacement semantics. It is restructured for bounded memory as Decision 6 of the umbrella requires:

1. **Prepare, outside the transaction.** Resolve the source:
   - for live work, fetch the `default_cards` bulk metadata and `/sets`, then download into the cache with `.part` and rename, reusing an existing cache file unvalidated as the baseline specifies;
   - for a local file, use the confined file (Decision 11);
   - for a seed, use the bundle.

   A local card file without a sets file pairs with the committed set seed and that seed's manifest provenance, as Phoenix does. Then apply the unchanged-source and seed no-op rules: insert a `skipped` audit, or return a no-op without one. Otherwise insert the `started` audit. A failure up to this point leaves a `started` audit unfinished, as the baseline specifies.
2. **Load sets in memory.** After the `started` audit and before streaming, parse the set source and resolve each set's `set_name`, `set_type`, `parent_set_code`, `icon_svg_uri`, `standard_release_root_code`, and standard-family membership, with the standard-family derivation and cycle protection, because print normalization needs them. A sets parse failure marks the audit `failed`.
3. **Stream once.** Read the cards through `GZipStream` when the file is gzipped, and `Utf8JsonReader` over a pooled buffer, one element at a time. For each element:
   - apply the validity rule, counting invalid rows into the skip summary with the baseline's wording and ordering;
   - normalize the print as Phoenix does, including `is_standard_family_print` from the resolved sets;
   - binary-COPY it, raw payload included, into a session temp table `stage_prints`;
   - keep a compact per-print record.

   The compact record holds exactly what the variation and featured-print passes read: the print `id` and `oracle_card_id`; `is_variation` and `variation_of_print_id`; the `print_display_sort_key` inputs (`is_standard_family_print`, `released_at`, `standard_release_root_code`, `set_code`, and `collector_number`); and the special-print inputs (`layout`, `set_type`, and `set_name`). Phoenix's per-Oracle streaming candidate is not kept, because the family pass always decides the featured print. Memory is bounded by these records (about 114,000 of them), never by payloads.

   A failure while streaming, including a fatal decode error, marks the `started` audit `failed` with the bounded summary and discards the staging table. Phoenix decodes inside its transaction, so the same failure becomes `failed` there too. Duplicate print ids in one source are deduplicated in staging, keeping the last occurrence, and count once toward `print_count` and the per-Oracle counts (Decision 10).
4. **Finalize, inside one transaction.** The transaction holds the catalog write lock (Decision 10). In order:
   - re-evaluate the seed no-op and unchanged-source rules against the now-locked catalog, closing the race between a bootstrap and a snapshot, and replace nothing when one now applies. An unchanged-source skip converts the `started` row to `skipped` with Phoenix's skipped fields (`finished_at` set, and `set_count`, `oracle_count`, `print_count`, `standard_family_print_count`, and `card_count` all 0, `skipped_count` 0, and `warning_summary` null). A seed no-op deletes its own `started` row in the same transaction, so the baseline "no audit" outcome holds (Decision 10);
   - upsert the sets resolved in step 2;
   - normalize variation roots, including parents outside this import and cycles (a cycle's root is the smallest print id in it, in UUID order);
   - choose featured prints in Phoenix's order (`finalize_oracle_builders`): build the variation families of each Oracle concept, take each family's base print (its first non-variation print), order the bases by `print_display_sort_key`, and take the first, using the injected clock's UTC date for the release bucket. Phoenix loads these prints without `payload`, so in this pick a print is special exactly when its `set_type` is `memorabilia` or `art_series`, its `layout` is `art_series` or `token`, or its row `set_name` contains "art series" case-insensitively. A token-layout print therefore counts as special even with Oracle text. This is parity, not a difference;
   - stage the Oracle rows, taking each Oracle concept's `name`, `face_names`, `search_text`, and `payload` from its featured print's staged row in SQL;
   - upsert Oracle cards, then prints, set-based with `INSERT … SELECT … ON CONFLICT (id) DO UPDATE`;
   - delete the provider prints, Oracle cards, and sets that are absent from the replacement;
   - complete the audit and the job.

   Any exception rolls the whole transaction back. A separate statement then marks the audit `failed` with a bounded error summary.

**Sort keys.** String parts of `print_display_sort_key` and the seed order compare in ordinal UTF-8 byte order (`COLLATE "C"` in SQL, `StringComparer.Ordinal` over UTF-8 bytes in .NET), matching Erlang binary ordering.

**Equivalence.** The target and Phoenix each import the committed seed into disposable databases on the same UTC day. The comparison sorts per-row SHA-256 digests by primary key, over every business column of `catalog_sets`, `catalog_oracle_cards`, and `catalog_prints`, excluding `catalog_import_id`, `inserted_at`, and `updated_at`. Each digest covers a canonical text built from `jsonb::text` for payloads, `numeric::text` for decimals, arrays cast to `text`, timestamps as UTC ISO 8601, `date` columns as ISO dates, and a fixed token for nulls. The audit rows are compared on status, selection, counts, skip summary, and provenance, except the set digest (Decision 10). Zero differences is the pass condition. A difference is fixed, never sanctioned, unless Decision 10 already names it.

### 8. Seed, bootstrap, regeneration, and symbology

- **Bundle location:** `Catalog:SeedDirectory` only selects where the copy of the committed bundle lives: the repository's `src/priv/catalog/mtg` on the host, or `/app/catalog-seed/mtg` in the image, which the Dockerfile copies from that directory. Bootstrap and the seed refresh job always read the committed bundle. The target never writes it in this change.
- **`catalog-bootstrap` mode (`pnpm target:catalog-bootstrap`):**
  - It runs the seed import inline, under the catalog write lock, as the web role. It writes no job row, as Phoenix's `mix catalog.bootstrap` does.
  - It applies the baseline no-op rules: when the latest completed import is any `full_default_cards` snapshot; or when it is a seed whose compared provenance matches the bundle.
  - `--force` reimports.
- **Seed refresh from the console:** "Queue seed refresh" enqueues `catalog.refresh {source_kind: seed}`, which runs the same path in the worker. A seed request carrying a file override is rejected, as the baseline specifies.
- **`catalog-seed-refresh` (host development command):**
  - It runs through `dotnet run` with no database.
  - It requires `--output <dir>` and supports `--from-file`. It fetches `default_cards` (unless a file is given), `/sets`, and `/symbology`.
  - It sorts cards by Phoenix's descending key and writes the gzipped seed, `sets_seed.json`, `symbology_seed.json`, and the manifest. Each is written to a temporary file and renamed in turn, with the manifest last. There is no all-artifact atomicity, as the baseline specifies.
  - Output is byte-deterministic for the same input. The command takes an injected clock: the manifest's generation time, and the `sets_updated_at` fallback when the response carries none, come from it. With the same clock and fixed response bodies and headers, two runs write byte-identical files.
  - Output is semantically equal to Phoenix's output (same rows and order), but not byte-equal, because the JSON encoders differ. A comparison runs Phoenix's `SeedBuilder` through `mix run` with app-env overrides for `Grimoire.Catalog`'s `seed_file_path`, `sets_seed_path`, and `seed_manifest_path` and `Grimoire.Catalog.Symbology`'s `seed_path`, all pointing at a scratch directory, and `SCRYFALL_API_BASE_URL` pointing at the same stub the target uses. It then compares decoded rows and their order with the target output. No Phoenix file changes.
- **Symbology copy:**
  - With `--update-symbology-copy`, the command also rewrites the embedded `symbology.v1.json` from the new bundle.
  - The byte-equality test now compares the embedded copy with the `symbology_seed.json` of the bundle the target reads. A refreshed copy therefore travels with its bundle.
  - Committing a regenerated bundle is out of scope while `src/priv` is frozen. This child proves the command against stubbed Scryfall responses and a scratch output directory.

### 9. Pricing and signals

**Pricing refresh** ports `refresh_mtg_pricing`:

- **Readiness gate:** when catalog state is `not_ready`, or the dataset fetch fails, it records a `failed` audit, exactly as Phoenix does. A catalog state of `absent` or `incompatible` (target-only states, which include an unverified marker) is refused first, with event `1563` and no audit, as imports are; the signal evaluation refuses the same way before it evaluates. Either job's attempt then fails and retries on the normal backoff.
- **Skip rule:** an unforced refresh whose source matches the latest completed or skipped refresh records a `skipped` audit.
- **Update:** chunks of 250 load only existing prints. A print counts as changed, as in Phoenix's `pricing_row_changed?`, when a price differs under decimal comparison, a finish flag differs, or the merged payload differs under `jsonb` equality on any of the five keys `prices`, `finishes`, `nonfoil`, `foil`, and `etched`. For changed prints it updates the six price columns, the finish flags, the merged `prices`, `finishes`, `nonfoil`, `foil`, and `etched` payload keys, and `updated_at`.
- **Counts:** matched, updated, and missing (`local − matched`).
- **No overall transaction:** it remains chunked, as the baseline allows. It holds the catalog write lock for its whole run.
- **Triggers:** browser control and the daily schedule only, as in Phoenix. `jobs run-schedule daily-pricing` (Decision 12) fires that schedule on demand through its own enqueue, so it counts as the schedule; neither the API nor any other CLI command enqueues pricing.

**Refresh signals** port `run_mtg_catalog_refresh_signals`:

- **Baseline:** the latest completed snapshot, compared as Phoenix does.
- **Signals:** `bulk_metadata_updated`, and `released_set_delta` over well-formed, already-released sets.
- **Decisions and text bounds:** `queue`, `reuse`, `skip`, and `failed`. Reasons are bounded to 280 characters and errors to 500, at most 8 signal keys are kept, and at most 64 set codes, each uppercased. Truncation stays grapheme-based with a trailing "…", as in Phoenix; this is parity, not a difference.
- **Atomicity:** a `queue` decision enqueues `catalog.refresh {source_kind: snapshot, force: false}` through `IJobEnqueuer` in the same transaction as the evaluation row. A partition conflict becomes `reuse`, linked to the existing job with its arguments unchanged.
- **Bad evaluator output:** a raising or invalid result becomes `failed` and enqueues nothing.
- **Shape refusal:** before evaluating, a catalog state of `absent` or `incompatible` is refused with event `1563` and no evaluation row (a target-only state, like the pricing readiness gate's).

**Freshness and console summaries** are computed at read time from the audit rows, with the baseline windows. Snapshot freshness uses a seven-day window over the latest completed snapshot. Pricing freshness uses a 24-hour window over the latest completed or skipped refresh. The boundary instant stays fresh.

### 10. Deliberate fixes and sanctioned differences

| Item | Phoenix | Target |
| --- | --- | --- |
| Catalog write lock | pricing and import run on separate queues with no lock; pricing's full-row upsert can resurrect a deleted print or fail its foreign key | import, seed bootstrap, and pricing take one PostgreSQL advisory lock, keyed by a fixed 64-bit constant named in code (`CatalogWriteLock.Key`); a second writer waits: a job within its one-hour attempt timeout, and `catalog-bootstrap` for up to 15 minutes before exiting `1` |
| Set digest | SHA-256 over Jason's re-encoding of the parsed `/sets` rows | SHA-256 over the fetched response bytes, as Phoenix already does for a local sets file. Consequence: the first target snapshot after cutover reimports once (handed to 6.2) |
| Missing source timestamp | the unchanged-source check raises on a null `source_updated_at` | a null value never matches, so the import proceeds |
| Server-local paths | any existing absolute path the server can read | only regular files inside `Catalog:ImportDirectory` (Decision 11); with `Catalog:ImportDirectory` unset, every server-local path is refused with `422` |
| Import request media type | JSON or form-encoded bodies | JSON only (a missing `Content-Type` is read as JSON); a present non-JSON `Content-Type` is `415` with the `errors` envelope (Decision 11) |
| Pricing queue concurrency | 2 | 1 per queue (`DisallowConcurrentExecution`); the write lock would serialize them anyway |
| Job summary `worker` | the Elixir worker module name | the job kind, for example `catalog.refresh` |
| Job identity | `oban_jobs.id` | `grimoire_operations.jobs.id`; historical `oban_job_id` values stay unread |
| Killed or stopped attempt | no Lifeline plugin runs, so a killed job stays `executing` until the stale scan | Quartz recovery or the reconciler records the stopped attempt, which consumes an attempt, then retries or discards (Decision 6) |
| Attempt timeout | Oban kills the job process after one hour | cooperative cancellation after one hour (`CancelAfter`); every database command and HTTP call in a handler has its own timeout and honours the token |
| Pruning | the Oban Pruner runs every 30 seconds and keys completed jobs on `scheduled_at` | a daily prune at 00:30 UTC keyed on the final timestamp (Decision 6) |
| Job errors | stored in full | each error bounded to 2,000 characters |
| Audit `error_summary` | unbounded | bounded |
| Catalog shape refusal | no shape versions exist | an import, pricing refresh, or signal evaluation while catalog state is `absent` or `incompatible` refuses with event `1563` and writes no audit or evaluation row; the job attempt fails and retries |
| Duplicate print ids in one source | the insert fails inside a 250-row batch; across batches the last occurrence wins | staging is deduplicated, keeping the last occurrence; each print id counts once toward `print_count` and the per-Oracle counts |
| Variation-cycle roots | depend on an unordered `SELECT` | chosen deterministically as the smallest print id in the cycle, in UUID order |
| Seed no-op found under the write lock | decided before any audit is inserted | the import has already inserted its `started` row, so it deletes that row in the same transaction; the visible outcome is still no audit |
| Admin action authorization | LiveView retry and cancel do not re-check administrator status after mount | every console action is a policy-protected request |
| Non-administrator denial | redirect to `/cards` with "You must be an internal admin to access this page." | redirect to `/` with "You do not have access to that page." |
| Missing job detail | redirect to `/admin` with a flash | an in-place not-found state |
| Cache directory | `GRIMOIRE_CATALOG_CACHE_DIR` or `~/.cache/grimoire/catalog` | `Catalog:CacheDirectory`, a Compose volume `target-catalog-cache` mounted into the worker |
| Duplicate print ids in a pricing source | each occurrence is counted toward matched and updated | the last occurrence is applied and counted once, as the import does |
| Payload price equality | Elixir map equality, so `1.0` and `1` differ | `jsonb` equality, so `1.0` and `1` are equal and such a row is not counted as updated |
| Missing pricing timestamp | the unchanged-source check raises when the stored `source_updated_at` is set and the remote one is null | a null remote value never matches, so the refresh proceeds, as the import does |
| Stale-scan failure on console load | the console crashes | the scan is best-effort: a failure logs event 1586 and the console still loads |
| Stale-attempt error text | "Last activity …" with the job's last heartbeat | the Operations stale-discard error text shared with the reconciler (Decision 6) |
| Scryfall bulk format | reads `download_uri` and `size`, and a card file as one JSON array; since Scryfall's November 2026 bulk-data change sends only `jsonl_download_uri` (a gzipped JSON Lines file) and `compressed_size`, the reference fails every live import with "Scryfall URLs must use HTTPS: nil" | `ScryfallBulkFields.Pair` takes `download_uri` with `size` when `download_uri` is a non-blank string, otherwise `jsonl_download_uri` with `compressed_size` when that URI is a non-blank string, otherwise the Phoenix pair (so a row with neither names `download_uri` and `size` as missing), for imports, pricing, signals, and seed regeneration; the seed command also maps a local `default-cards-<stamp>.jsonl[.gz]` name to its `.jsonl.gz` URI. A card file named `.jsonl` or `.jsonl.gz` streams as JSON Lines (every top-level value must be an object), and any other name stays a JSON array. Because JSON Lines has no closing token, an empty JSON Lines file is a decode failure, and every gzipped card file must decompress to the length its last four bytes (ISIZE) record, which assumes a single gzip member, as Scryfall's file and the seed are (the 6.3 live import confirms Scryfall's); a plain `.jsonl` file cut at a line break remains undetectable. Consequence: the first signal after the change sees a new download URI and size and queues one snapshot, and the first pricing refresh after it is not skipped |

Everything else matches Phoenix, including behavior the baseline deliberately keeps:

- an unvalidated cache reuse;
- an unfinished `started` audit after a preparation failure;
- the best-effort stale scan;
- a whole-import rollback when a set row lacks its identifier;
- second-precision provenance comparison;
- no catch-up of missed schedules;
- string ordering in sort keys (ordinal UTF-8 bytes match Erlang binary ordering, Decision 7);
- grapheme-based signal text truncation with "…" (Decision 9);
- confirmation before both retry and cancel in the console;
- browser and CLI recovery restricted to catalog and pricing jobs;
- a `413` for an import body over 16 KiB on both transports (Decision 11; Phoenix had no import-specific limit);
- console timestamps in UTC ISO 8601 everywhere, matching Phoenix's job page; the Phoenix console's locale-formatted times wait for the shared locale formatter.

### 11. Administrator surfaces

**`POST /api/v1/admin/catalog/mtg/import`** (bearer, `catalog:admin` scope policy plus `InternalAdministrator`, mapped literally ahead of the `/api/v1` fallback) keeps the baseline contract:

- **Request binding:** the body binds loosely as a raw JSON object, so a value such as `"force": "yes"` is normalized rather than rejected by the binder. The public document describes it as a `CatalogImportRequest` schema.
  - `source` is required and must be `seed` or `snapshot`, trimmed and lowercased.
  - `force` is truthy only for `true`, `"true"`, `"1"`, or `1`; anything else, or omission, is `false`.
  - `from_file` and `sets_from_file` are trimmed, and blank or non-string values are ignored.
- **Responses:**
  - `202` returns the complete job summary under `data`, including on a partition conflict.
  - `422` returns `{errors: {field: [message]}}`, with an unsupported source under `errors.source_kind`. An empty body, JSON `null`, or a JSON value that is not an object also fails under `errors.source_kind`.
  - `400` with `errors.detail` answers malformed JSON, and `415` with `errors.detail` answers a present non-JSON `Content-Type` (Phoenix also accepts form-encoded bodies; Decision 10).
  - `413` with `errors.detail` answers a body over 16 KiB (`RequestSizeLimit`), before validation.
  - `401` and `403` use the existing identity envelopes. The scope check comes first, then the administrator check.
- **Server-local paths:**
  - Each must be absolute and canonicalize to a regular file inside `Catalog:ImportDirectory`. Compose mounts `./.tmp/catalog-imports` read-only at `/imports` in web and worker. When `Catalog:ImportDirectory` is unset, every server-local path is refused.
  - Otherwise the request fails with `422` under the field's own name.
  - Files are accepted only for `snapshot`. A file on a `seed` request fails with `422` under that field's own name, as in Phoenix.

**Job summary.** The public document gains a complete `CatalogRefreshJobSummary` with every field the baseline lists, including the `pricing_refresh_*` fields and `domain` values `card_data` and `pricing`. This fixes Phoenix's narrower schema. The label and operation values match Phoenix's `job_summary.ex`:

| Field | Values |
| --- | --- |
| `domain` / `domain_label` | `card_data` / `Card Data` for `catalog.refresh`; `pricing` / `Pricing` for `catalog.pricing_refresh` |
| `operation` | `catalog_refresh` or `pricing_refresh` |
| `operation_label` | `Seed refresh` (source kind `seed`), `Snapshot refresh` (`snapshot`), `Catalog refresh` (any other source kind), or `Pricing refresh` |
| `state_label` | `Queued` (`available`), `Scheduled`, `Running` (`executing`), `Retryable`, `Completed`, `Cancelled`, or `Discarded` |

**Browser transport** (session, `InternalAdministrator`, antiforgery on unsafe methods, Problem Details). The browser contract is camelCase, while `/api/v1` stays snake_case:

- the import request is `{source, force, fromFile, setsFromFile}`, normalized as above, so a blank `fromFile` means no file on every source. The Vue local-import form requires a cards path on the client, as Phoenix's local form does, before it sends the request;
- a body over 16 KiB answers `413` with `type` `urn:grimoire:problem:payload-too-large`;
- the browser job summary carries the same data as the public summary, with camelCase names (`domainLabel`, `importStatus`, `pricingRefreshId`, and so on);
- a validation failure answers `400`, the existing `/app-api` validation Problem Details status and shape (`type` `urn:grimoire:problem:validation`, `title`, `instance`, `traceId`, and an `errors` object mapping each field to string messages), with camelCase field keys `sourceKind`, `fromFile`, and `setsFromFile`;
- conflicts and missing jobs use their own Problem types: `urn:grimoire:problem:catalog-not-ready` (`409`, pricing enqueue), `urn:grimoire:problem:job-ineligible` (`409`, retry or cancel, with an extension member `job` holding the current summary), and `urn:grimoire:problem:job-not-found` (`404`).

| Route | Purpose |
| --- | --- |
| `POST /app-api/admin/operations/console` | runs the best-effort stale scan, then returns the console sections |
| `GET /app-api/admin/operations/jobs/{id}` | catalog or pricing job detail with its audit outcome; any other kind or a missing id is `404` `job-not-found` |
| `POST /app-api/admin/catalog/mtg/import` | snapshot, seed, or local import, with the same validation as the API, as `400` validation Problem Details (the existing `/app-api` convention; `/api/v1` keeps `422`) |
| `POST /app-api/admin/catalog/mtg/pricing-refresh` | enqueue pricing; `409` `catalog-not-ready` when the catalog is not ready |
| `POST /app-api/admin/operations/jobs/{id}/retry` and `/cancel` | the Decision 6 recovery for `catalog.refresh` and `catalog.pricing_refresh` jobs; `200` with the summary, `409` `job-ineligible`, or `404` `job-not-found` for any other kind or a missing id |

**Console sections** match the Phoenix console:

- **Refresh health per domain:** freshness, latest success, source timestamp, open failure count, the latest two failures, and queue counts.
- **Card data:** snapshot freshness, the latest snapshot job, eight recent jobs, the snapshot, seed, and local-import controls, and smart-signal evidence (eight rows, loaded within 250 ms, or an explicit degraded state).
- **Pricing:** freshness, the ready gate, the enqueue control, the schedule label, the latest attempt, and eight recent jobs with retry and cancel.

Each section loads independently, and a failing source renders its own degraded state. Product access and usage are absent until `migrate-analytics` adds them.

**Session flag.** `AccountSessionStatus` gains `isAdministrator`, a boolean that is always present, as an additive Accounts transport change read from the current-user contract (Decision 1). The Vue guard uses it only to route the user. The server still authorizes every call.

**Vue:**

- **Routes:** a lazy `admin` feature with `/admin` and `/admin/jobs/:id`, both with `requiresSession` and `requiresAdministrator` meta. The header shows an "Admin" link only to administrators.
- **Denial:** a signed-in non-administrator is redirected to `/` with an announced "You do not have access to that page." An anonymous visitor goes to sign-in with the return path preserved. A `403` from any admin call invalidates the cached session status, so the Admin link disappears, and then applies the same denial redirect.
- **Problem types:** the views branch on the Problem `type`, never on the status alone, because `409` also means `principal-changed`.
- **States and focus:** both views render loading, results, degraded-section, not-found (in place, for a missing or non-catalog job), and unexpected-error states. Actions confirm both retry and cancel, as Phoenix does, announce outcomes, and re-read the console.
- **Budget:** the `admin` bundle group is 60 KiB gzip.

### 12. Operator commands and topology

| Command | Mode | Behavior |
| --- | --- | --- |
| `pnpm target:catalog-bootstrap [--force]` | `catalog-bootstrap` | inline seed import (Decision 8); runs as a one-shot `target-web` container reading the image's seed copy, with no cache; exit `0` on import or no-op, `1` on failure |
| `pnpm target:catalog-sync [--force] [--from-file …] [--sets-from-file …]` | `catalog-sync` | validates and enqueues a snapshot refresh, then prints the job summary; never executes; exit `0` on enqueue or reuse, `2` on validation failure |
| `pnpm target:jobs list [--queue …] [--state …]` | `jobs` | recent jobs of every kind, newest first, bounded to 50; exit `0` |
| `pnpm target:jobs retry <id>` and `cancel <id>` | `jobs` | the Decision 6 recovery with actor `cli`, for `catalog.refresh` and `catalog.pricing_refresh` jobs only; exit `2` when ineligible, missing, or of any other kind |
| `pnpm target:jobs run-schedule <name>` | `jobs` | fires one registered schedule now through Quartz's own `IScheduler.TriggerJob` on the schedule enqueue job with that schedule's stored data, so the job is queued through the same enqueue and partition rules as its cron fire; waits up to 60 s for a worker to run the manual fire, then prints the queued or reused job and its Operations `JobSummary` (camelCase, every job kind) on stdout, with logs on stderr; exit `0` on enqueue or reuse (reuse only of the incomplete job that held the partition before the fire), `2` for an unknown schedule name, `1` when no worker ran the fire in time (the fire is withdrawn, so nothing runs later) or the fire ran but queued no job (the enqueue failed; see the worker log). Added 2026-11-21 at the Repository Owner's direction, in place of editing Quartz's tables to trigger evidence runs |
| `dotnet run … -- catalog-seed-refresh --output <dir>` | host only | Decision 8 |

**Runtime modes.** Every new mode gets a `TargetDatabaseGuardModes` policy. `catalog-bootstrap`, `catalog-sync`, and `jobs` are marked writers (each writes catalog or job rows through the web role), and `worker` follows the web policy. `catalog-seed-refresh` resolves no database.

**Compose.** `compose.target.yml` gains `target-worker` (same image, `worker` command, web role, cache and import mounts, healthcheck on the process, `stop_grace_period: 30s`) and the `target-catalog-cache` volume. `.dockerignore` gains `.tmp`, so import files never enter the build context. `pnpm target:start` starts the worker with web. `pnpm target:stop` and `reset` affect only the target project.

### 13. Diagnostics and read indexes

**Diagnostics:**

- **New event ranges:** 1500–1599 for catalog operations (import prepared, skipped, completed, failed; bootstrap no-op; pricing; signal decision) and 1600–1699 for jobs (enqueued, conflict, claimed, completed, retry scheduled, discarded, cancelled, recovered, reconciled, pruned, administrator action). The orchestrator reserves both blocks in `TargetDiagnosticEvents*.cs` in Slice 2 and hands each lane its sub-block in the lane brief.
- **Fields:** events carry the job id, kind, queue, attempt, the audit id, counts, and elapsed time.
- **Never logged:** payloads, file contents, server-local paths beyond their base name, set codes beyond the bounded signal summary, or connection details.
- **Readiness:** `/health/ready` reports the worker-independent catalog state. Worker liveness is the Compose process check, and it never makes web unready.

**Read indexes.** After the catalog is target-owned, the orchestrator runs `EXPLAIN (ANALYZE, BUFFERS)` for every `workloads.json` read on a target-imported seed, with the same resource limits as the archived run.

- **Budgets:** the Phoenix baseline is recomputed (`reference.exs --explain`) on the parity database under the same limits, and the archived budget formula is applied per workload. As archived, every repetition's p95 must meet its budget at concurrency 1.
- **Admission:** an index enters manifest v3, on both the create and the upgrade paths, only if all three hold:
  - it removes a measured sequential scan or sort on a budgeted workload;
  - the median of the per-repetition p95s over three repetitions is lower with the index than without it;
  - import duration, measured as the median of three seed bootstraps with and without the index on the same host, grows by no more than 10%.

Admitted indexes are named `ix_catalog_*`. A remaining miss stops for the owner's decision, as in the archived child. One pre-approved exception (Repository Owner, 2026-11-21): browse page 1 may miss only on its first concurrency-1 repetition after a `target-web` restart, by at most 5% of its budget, when its later repetitions meet the budget; the run records it and continues.

### 14. Evidence

| Evidence | Pass condition |
| --- | --- |
| Import equivalence | Decision 7, zero differences on the committed seed |
| Differential reads | the archived harness, rerun with the target reading a catalog it imported itself from the committed seed and Phoenix reading its own seeded import, on the same day: zero unsanctioned differences under the unchanged sanction list |
| Performance | Decision 13 |
| Failure injection, in process | Testcontainers PostgreSQL 16 and `FakeTimeProvider`, with a test-only fault-point seam. Each case asserts the business-effect count, the job's terminal state and attempts, and no orphaned trigger: (1) throw before commit leaves no business row, job, or trigger; (2) stop after commit and before the first fire, then the job runs once after restart; (3) stop after claim, then recovery, by either path (Quartz recovery or reconciler rescue), records the stopped attempt exactly once and the job runs once more; (4) stop after the handler's business commit, then a re-fire exits as a duplicate with effect count 1; (5) timeout, then retry until discarded with errors recorded; (6) 50 parallel enqueues in one partition create one job; (7) two schedulers with one started, then web never executes and each trigger runs once; (8) a schedule fire racing an operator enqueue reuses the partition; (9) runtime stopped across three daily occurrences fires none of them and the next is correct; (10) retry and cancel races fail closed; (11) prune at seven days plus one second removes job rows and keeps audits; (12) a deleted trigger for an available job is recreated by the reconciler and runs once; (13) a graceful stop mid-attempt interrupts it without a write, and after the next start either recovery path records the stopped attempt exactly once and the job runs once more; (14) a connection drop after claim leaves the row `executing`, and the reconciler rescues it after the five-minute grace period; (15) a stuck `executing` `catalog.signal` row is rescued, so the next daily signal is not blocked by its partition; (16) the reconciler sees a pending Quartz recovery trigger for a job and creates no second trigger; (17) retrying a `retryable` job with a pending backoff trigger replaces that trigger and the job runs once; (18) a stale scan that discards a still-running attempt makes that attempt's guarded final write roll back its business transaction; (19) a recovering fire that claims the job and runs longer than five minutes keeps its live fired entry and is not rescued by the reconciler; (20) a handler's one-hour timeout records an ordinary attempt failure, while a shutdown cancellation writes nothing; (21) on real time, not `FakeTimeProvider`, because it waits on a real database lock and Quartz's firing loop: an enqueue and a signal evaluation, each held at a test-released fault-point gate before its enlisted schedule, do not delay an unrelated serial trigger that falls due while held, and a command interceptor fails the case if any business command runs on the transaction after the enlisted schedule |
| Failure injection, real process | the worker container is killed with SIGKILL mid-import: the previous catalog is unchanged, the attempt's `started` audit stays unfinished, either recovery path (Quartz recovery or reconciler rescue) records the stopped attempt exactly once, and the next attempt completes. Killed between enqueue commit and first fire, the job runs once after restart |
| Full live import | with the worker limited to 2 CPUs and 2 GiB, `catalog-sync` imports the live Scryfall `default_cards` into an isolated target and completes without OOM, recording duration and peak memory; a following signal evaluation decides `skip` |
| Developer recovery | a scripted rehearsal of reset and re-bootstrap, a failed import followed by retry, a cancelled queued job, worker downtime with a backlog that drains on start, and `jobs` CLI recovery, each with its documented command |
| Admin surfaces | contract tests for both transports, including the identity scenarios; the accessibility matrix rows for both views and the denial; the browser journeys |

### 15. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, and an archive rehearsal in a throwaway worktree |
| G7 | Slice 2: every Decision 2 spike check passes, and the umbrella records "chosen 2026-11-18; spike passed" with G7 still pending. Slice 3: the Decision 14 in-process suite passes (task 3.7), covering retries, timeouts, cancellation, uniqueness, stale recovery, and single schedule ownership, and G7 closes in the umbrella |
| Scenario map | every added or modified requirement and scenario of the seven capabilities, the thirteen handed-over `catalog-management` scenarios, the operations scenarios, the administrator import operation, the three baseline `public-api` "Administrator Catalog Import Contract" scenarios, the import-specific "Bearer Actor and Scope Enforcement" scenarios "Reject a non-administrator catalog importer" and "Demote an administrator after token issuance", and the two `identity-and-access` administrator scenarios name a passing test. Handed off to `migrate-analytics`: the product-access and usage parts of the baseline scenario "Internal administrator opens the operator console", and the product-event and analytics-snapshot sources of the baseline scenario "Diagnostic source fails" |
| Shape | create (including an adopted database with no catalog tables), upgrade, verify, partial-set and ownership refusals, optional `oban_jobs` foreign keys, shape-version gating, step order (Operations 650 before catalog 700), grants and facts, and the extension install |
| Contract | both transports field by field (snake_case on `/api/v1`, camelCase on `/app-api`), the complete job summary and its pinned label values, `422` field keys, the `400` and `415` body outcomes, the browser Problem types, the `401` and `403` order, path confinement, generated documents (including `CatalogImportRequest`) and `schema.ts` without drift |
| Jobs | the Decision 14 in-process suite and the schedule, partition, and retention tests |
| Evidence | import equivalence, differential, performance, real-process failure injection, full live import, and recovery rehearsal |
| Browser | accessibility matrix rows, admin journeys, denial journeys, and budgets |
| Full | `pnpm target:validate` with `stack.mjs verify` updated (`not_ready` on a clean stack, worker running, no `inspect-legacy`) and external-mode e2e. `mix precommit` is not required, because no Phoenix file may change |
| Review | independent plan review (operations and jobs, data and ingestion, contract and browser lanes) and implementation and evidence review per slice, until no material feedback remains |

### 16. Slices, ownership, and concurrency

- **Slice 1, plan approval:** strict validation, the three plan-review lanes, the umbrella edits in Decision 1, and one commit.
- **Slice 2, G7 entry spike and Operations persistence:**
  - The orchestrator runs it. It adds the `Directory.Packages.props` pins; `OperationsDbContext`, the `jobs` table, and the Quartz tables in `grimoire_operations`; the Operations migration step (an `ITargetMigrationStep` in the Operations feature, ordered by the new `OperationsMigrations = 650` constant in `PlatformPersistenceContracts.cs`); the web-role grants and fact-check entries for `grimoire_operations`; the reserved diagnostic blocks 1500–1599 and 1600–1699; and spike tests under `tests/Grimoire.Server.IntegrationTests/Operations/`.
  - The extension-install check (Decision 3) runs here too.
  - Commit with evidence. Record G7 as "chosen 2026-11-18; spike passed" (still pending), or stop for the owner.
- **Slice 3, foundations,** in two worktree lanes reset to the Slice 2 commit:

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | P, catalog persistence | `Features/Catalog/Internal/Persistence/**`, the v3 manifest and `CatalogShapeStep`, the shape-version platform migration, legacy removal in source, test files, and e2e (`src/frontend/e2e/fixtures/**`, `e2e/support/stack.ts`), the data-only v3 fixture, catalog states, and their tests | create, upgrade, verify, and every refusal pass against clean and Phoenix-migrated databases; every existing catalog read test passes on target tables |
  | O, operations | `Features/Operations/**` beyond what Slice 2 landed, the `worker` mode body, and the Decision 14 in-process suite | the in-process suite passes; registers nothing outside `Features/Operations` |

  The orchestrator owns `Program.cs`, `TargetRuntimeMode`, guard policies, `Infrastructure/Persistence` registrations, `PlatformMigrationRunner.cs`, `PlatformPersistenceContracts.cs`, the grant and fact lists, `TargetDiagnosticEvents*.cs`, `compose.target.yml`, `Dockerfile`, `.dockerignore` (adding `.tmp`), `scripts/target/stack.mjs`, `scripts/target/fixtures/compose-config.json`, `package.json` (removing `target:inspect-legacy`), and `Directory.Packages.props`. It integrates the lanes, compares copied files byte for byte, and commits after review. G7 closes once the integrated in-process suite passes.
- **Slice 4, catalog operations,** in two lanes. The orchestrator freezes the `IScryfallSource` contract, the `CatalogWriteLock` contract, and the audit entity records in the lane briefs.
  - **Lane I, ingestion:** the Scryfall client, the import engine, bootstrap, seed refresh and its Phoenix `SeedBuilder` comparison, symbology, path confinement, and their tests.
  - **Lane R, recurring work:** pricing, signals, freshness, the console read model, and the job and audit summaries.

  Each lane adds its diagnostic events inside the sub-block its brief assigns.
- **Slice 5, administrator surfaces and commands,** in two lanes:
  - **Lane T, transports:** both administrator transports in `Features/Catalog/Internal/Admin`, the session flag, the commands, the administrator-action events inside its reserved sub-block, the redaction tests, and the documents, which the orchestrator regenerates.
  - **Lane V, Vue:** the `admin` feature, the guard, the header link, budgets, accessibility rows, and journeys.
- **Slice 6, evidence and documentation:** Decision 14's evidence, the index work, `README.md`, `docs/architecture.md`, the development and operations guides (including removing their legacy-connection references), the parity README, full validation, broad review, and a commit. The orchestrator owns the documentation.
- **Slice 7, archive:** verification against every scenario, the umbrella 5.2 tick, archive with normal sync, and a commit.

Only the orchestrator runs `pnpm target:*`, Compose, or the parity databases. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`. No step in this change reads or writes the preserved database.

## Risks / Trade-offs

- **Quartz enlistment fails on the pinned stack.** The entry spike passed on 2026-11-18, and the reconciler already closes the crash gap without enlistment. A full fallback removes Quartz and keeps the job record.
- **An enlisted transaction stalls the cluster's firing.** Quartz holds `TRIGGER_ACCESS` from the enlisted schedule until commit. Every enlisted write schedules last and stays short (Decision 2's spike result), and Decision 14's case 21 enforces it.
- **Quartz upgrades require schema migrations.** Versions are pinned exactly, and an upgrade is a deliberate change that carries the new script as an EF migration.
- **Import memory or duration under 2 GiB.** Single-pass streaming with COPY bounds memory by the compact records, never by payloads. The full live import is the proof, and a miss stops for the owner.
- **Equivalence drift in `jsonb` payload numerics or the featured-print date.** Both sides run on the same UTC day from the same seed, and every difference is investigated rather than sanctioned.
- **Removing the legacy connection loses the canonical read path.** It was used once for evidence in 5.1. Cutover adopts canonical tables through the shape path instead.
- **Concurrency 1 per queue.** Pricing for distinct files runs serially; it never ran usefully in parallel under the write lock.
- **No catch-up for missed schedules.** On a laptop that is off at 00:00 UTC, scheduled work may rarely run. This preserves the baseline, and operators use the console or `catalog-sync`.

## Migration Plan

Target-only. `migrate` on an existing developer target database adds the shape-version table and drops `legacy_catalog_verifications` (platform migrations), creates `grimoire_operations` (step 650), creates the catalog tables (step 700), and grants the web role. Developers then run `pnpm target:catalog-bootstrap`. Rolling back the change means checking out the previous revision and running `pnpm target:reset`. No preserved or canonical data is involved.

## Open Decisions

None. The Repository Owner chose Quartz.NET 4.7 for G7 on 2026-11-18. Every other choice above is an orchestrator decision recorded with its reason.

## Plan Review Evidence

Three independent read-only lanes reviewed the plan on 2026-11-18. Their reports were not committed.

### Round 1 (2026-11-18)

| Lane | Material findings | Incorporated change |
| --- | --- | --- |
| Operations and jobs | One P1: an `executing` row could stay stuck after a graceful stop or a dropped connection, blocking the global signal partition. Seven P2s: no attempt-number guard on claims and final writes; the backoff was not Oban's default; two different recovery rules; unnamed differences (recovery consumes an attempt, cooperative timeout, prune cadence, bounded errors, recovery kinds); enqueue could return no job after a conflict; G7 closed before the umbrella's failure-injection evidence; shared files and migration order left unowned | Shutdown interruption and recovery of cancelled firings, the reconciler's stuck-attempt rescue, expected-attempt claims and guarded final writes, `15 + 2^attempt` backoff, one recovery rule, five Decision 10 rows, a conflict loop under `READ COMMITTED`, two-stage G7 closure, and the Operations step at 650 with orchestrator-owned shared files and reserved event blocks |
| Data and ingestion | One P1: the featured-print rule was wrong. Ten P2s: stream-phase failures, set resolution order, the bootstrap and snapshot race, identity-only adoption fixtures, table ownership on upgrade, the v3 read fixture, the pricing change check, a stale identity scenario, untestable seed determinism with no Phoenix comparison, and an ambiguous performance gate | Phoenix's featured-print order and compact record, failed audits for stream failures, sets resolved before streaming, a recheck under the write lock, creation on an adopted database with no catalog tables, the `ownership` refusal, the data-only v3 fixture, `jsonb` equality in the pricing check, the writer-mode scenario, a clock-injected seed refresh with a Phoenix `SeedBuilder` comparison, and a recomputed baseline with defined comparison rules |
| Contract, browser, and governance | Seven P2s: snake_case browser names, untyped `409` responses colliding with `principal-changed`, retry and cancel not limited to catalog and pricing jobs, unspecified `/api/v1` body handling, missing baseline import and bearer scenarios in the map, a scenario naming the removed `inspect-legacy` mode, and no e2e state or administrator strategy | camelCase browser fields and `isAdministrator`, three Problem types branched on by type, kind-limited recovery, loose binding with the `422`, `400`, and `415` outcomes, the completed scenario map, the writer-mode scenario, and the e2e server and seeding strategy |

There was no P0. Adopted P3s include `SchemaProvisioning = Validate`, the exact Quartz privilege list, a separate cron enqueue job, the `scheduled` state's use, recorded bad-argument errors, pinned summary labels, the session invalidation after a `403`, refusing every path without an import directory, the explicit shape-version revoke, the digest text form, `.dockerignore`, and the banlist handoff. Two orchestrator adjustments followed: browser validation answers `400`, the existing `/app-api` convention, and `catalog-sync` is a marked writer.

### Round 2 (2026-11-18)

| Lane | Material findings | Incorporated change |
| --- | --- | --- |
| Operations and jobs | Two P2s: the reconciler could rescue a healthy attempt started by a Quartz recovery trigger; a shutdown cancellation and a timeout cancellation were indistinguishable | The claim stores `fire_instance_id`, and the rescue applies only when that fired entry is gone or its instance is not checked in, with the grace starting on first observation; `ShutdownJobInterruption = Always`, and the runner rethrows on shutdown without writing |
| Data and ingestion | Two P2s: the deciding featured pick used the wrong special-print inputs; the recheck under the lock had no defined audit outcome | Phoenix's payload-free special rule; a skip converts the `started` audit to `skipped`, and a seed no-op deletes its own `started` audit |
| Contract, browser, and governance | One P2: two places still said `422` for browser validation | Both now say `400` |

Adopted P3s: create-or-replace retry triggers, transient retries only for standalone final writes, the step 650 class and constant, either-path recovery assertions, the `oban_jobs` foreign keys on the create path, duplicate prints counted once, the missing-`Content-Type` rule, and wording fixes.

### Round 3 (2026-11-18)

All three lanes confirmed every earlier finding resolved and closed with no material findings. Two P3s were adopted: the converted `skipped` audit also zeroes `skipped_count` and nulls `warning_summary`, and the design's media-type wording now matches the spec.

## Implementation Review Evidence

### Slice 2 Operations Review (2026-11-18)

One independent read-only operations lane reviewed the spike code, tests, and recorded evidence. Its reports were not committed.

| Round | Material findings | Incorporated change |
| --- | --- | --- |
| 1 | Three: the enlistment test used a raw Npgsql transaction rather than the caller's EF transaction; the lock-hold test trusted Quartz's own fire time and asserted no blocking; the Compose extension check was not run | Enlistment through an `OperationsDbContext` transaction with the production interceptor and a three-row `xmin` proof; an in-job wall clock with lower and upper bounds and a hold precondition; the Compose check run by the orchestrator |
| 2 | Two, in the design text: the lock-hold rule contradicted Decision 9's atomicity rule, and no test enforced it | The rule now follows Decision 9 and is enforced by the new Decision 14 case 21 |
| 3 | None | Case 21 runs on real time behind a released gate, and a command interceptor catches business commands after the schedule |

Adopted minors: a cron early-fire tolerance, the spike host's stdin exit guard, the `fire_instance_id` to `entry_id` assertion, `max_attempts >= 1` always sent by EF, observed numbers labeled apart from asserted bounds, and the companion-package architecture test in task 3.6.

### Slice 3 Data And Operations Review (2026-11-20)

Two independent read-only lanes reviewed the integrated Slice 3 tree, one for catalog persistence and data and one for operations. Their reports were not committed.

| Lane and round | Material findings | Incorporated change |
| --- | --- | --- |
| Data, 1 | None | Minors adopted: an index-name collision preflight on every path, extensions installed on every path, a security-snapshot rollback assertion, role-membership and database `CREATE` facts, no `verified` origin (a restamp keeps the origin; a verify run with no row stamps by the marker origin), stale "legacy" wording in e2e, the Phoenix fixture's capture note, and tests for create beside `oban_jobs`, upgrade without it, and the worker's guard policy |
| Data, 2 | None | Minors adopted: a missing extension without database `CREATE` refuses in preflight, a standalone type named like a catalog table refuses, and the inspection-database theory gains a `worker` row |
| Operations, 1 | One: case 19 held only through in-memory `ActiveFires`; a fired entry of a lapsed instance was never rescued, and another live instance's entry was not shown safe | The reconciler judges liveness by the fired entry plus a current `qrtz_scheduler_state` check-in under Quartz's own rule, rechecked under the row lock; two case 19 tests. Minors adopted: shutdown decided by the token, `verify` checks the worker's check-in, bounded worker-start retry (event 1619), durable jobs added without replacement, reconciler paging and `ERROR` trigger removal (event 1618), corrected event labels, the enqueuer checks the server's actual isolation, a wider Quartz pin test, and `lstat` checks in `ensureImportDirectory` |
| Operations, 2 | One: a pending-recovery deferral counted a running recovering fire's own trigger, so a dead recovering fire could block its job forever and masked the case 19 liveness test | Recovery triggers defer a rescue only while `WAITING`, `ACQUIRED`, or `BLOCKED`, read from the raw trigger state; the case 19 test became a theory proving liveness alone keeps each row alive (a mutation that empties liveness fails both rows); a dead recovering fire with a leftover trigger is rescued after grace |
| Operations, 3 | None | One minor carried to task 4.5: a recovering fire's entry is not yet in `ActiveFires` for a moment after Quartz writes it |

Closeout: no further material feedback in either lane.

### Slice 4 Ingestion And Operations Review (2026-11-21)

Two independent read-only lanes reviewed the integrated Slice 4 tree, one for ingestion and one for operations. Their reports were not committed.

| Lane and round | Material findings | Incorporated change |
| --- | --- | --- |
| Ingestion, 1 | None | Minors adopted: the seed-refresh host registers only `AddCatalogSeedRefresh()` and builds under Development validation; Erlang `[short]` floats use scientific notation at 2^53 and above; the sets file is read once for its digest and its load, and the card file is confined again when it opens; the Phoenix dump script is committed, with both opt-in comparisons documented and run |
| Ingestion, 2 | None | One minor accepted: no import-level test swaps the card file after the `started` audit. The preparer tests cover the confinement refusal, and the import's failure path after `started` is shared with every streaming failure, which is tested |
| Operations, 1 | One: case 21 used a test-only signal kind and the three-argument enqueue, so neither the real signal command nor its continuation was tested, and no test showed a signal rollback | Real `catalog.signal` queue, reuse, and throw tests, with a guard on every `CatalogDbContext` and an `AfterEnqueueSchedule` fault point; the original flow moved to the continuation overload. Minors adopted: pricing audit updates require `started`; the stale scan also fails `started` audits left by an earlier partial scan, through the published `JobRecoveryErrors.Stale`; updated pricing ids are counted across the whole run; tests for the Decision 10 pricing rows. One minor accepted: the lease's lock-check window |
| Operations, 2 | None | Minors adopted: the real-time case 21 tests pause the recurring-schedule group, so a midnight UTC schedule cannot reach their fault handlers; a pricing run whose audit a stale scan already failed returns that row and logs no completion; and the case 19 fireable-trigger count is scoped to its job (a midnight crossing failed it). The sorted flow-name assertion proves only that both flows were scheduled; the order is proved by the per-flow marks inside the enqueue |
| Operations, 3 | None | Both minors closed; one doc-comment minor adopted: `RunAsync` documents that it returns a row a stale scan already failed |

Closeout: no further material feedback in either lane.

### Slice 4 Post-Commit Audit (2026-11-21)

An independent audit of the committed Slice 4 tree found four issues, all fixed with Slice 5:

| Finding | Severity | Change |
| --- | --- | --- |
| A schedule unique key of `""` was stored as NULL, so daily pricing ran with no partition | P2 | `ScheduledEnqueueJob` leaves a null key out of the trigger data; case 8 is a theory over `"global"` and `""` |
| The fake-clock harness started at the wall clock, so a long pump could cross the 00:00 UTC schedules | P3 | `OperationsHarness` starts at noon UTC |
| A schedule trigger stuck in `ERROR` was never repaired | P3 | the registrar re-stores a matching trigger in `ERROR` |
| Pricing lock tests slept instead of observing the lock wait | P3 | they poll `pg_locks` for the ungranted advisory lock |

### Slice 5 Administrator Surfaces Review (2026-11-21)

| Lane and round | Material findings | Incorporated change |
| --- | --- | --- |
| Contract, 1 | Two P2s: `run-schedule` built its own trigger instead of calling `IScheduler.TriggerJob`, which the owner's direction names; and a fire whose enqueue failed was reported as a reuse with exit `0` | `JobScheduleRunner` calls `TriggerJob` and tracks the manual fire by key; reuse needs an incomplete partition holder from before the fire; new outcomes `NoWorker` (fire withdrawn) and `NoJob` exit `1`; tests for both. P3s adopted: Decision 12 exit codes and output streams, the `413` in Decisions 10 and 11 and the public-api delta, events 1520–1525 carry the request trace id, command logs go to stderr, and tests for a CLI cancel of a running job and a browser demotion mid-session |
| Contract, 2 | None | Minors adopted: a fire that is running at the deadline is awaited rather than withdrawn, and the no-worker scenario allows the pre-existing holder's reuse. Accepted: two concurrent `run-schedule` commands can each wait for both fires |
| Browser, 1 | None | Minors adopted: a `job-ineligible` answer with no job, `413` copy, grapheme truncation, session-branch tests, `sourceKind` focus, exact e2e selectors, Admin link order, Reload Console debounce, and a `401` that leaves the session signed in. Recorded in Decision 10: UTC ISO console timestamps. Not adopted: a sets-path error from the blank-path client check, because Phoenix's only sets-path error needs the server's file system |

Closeout: no further material feedback in either lane.

### Slice 6 Evidence And Documentation Review (2026-11-21)

| Lane and round | Material findings | Incorporated change |
| --- | --- | --- |
| 6.3a plan, 1 | None blocking. Medium: a JSON Lines file has no closing token, so an empty file or a gzip file cut at a line end would import as fewer cards, or none | An empty JSON Lines file is a decode failure. Every gzipped card file must match its trailer's ISIZE (single member). Wording unified on "top-level value". The seed command maps `.jsonl[.gz]` names to their URI. One non-blank "present" rule. Format and gzip are chosen from the same opened path. Pricing and signal tests added |
| 6.3a implementation, 1 | None | Lows adopted: the third pairing branch and the single-member assumption written into the spec and design; the "whitespace-separated" wording dropped; trailer-cut tests for a stripped trailer and a missing ISIZE. Accepted: the end-to-end JSON Lines snapshot is evidenced by the live `s6-live-2` import rather than an integration test |
| Broad evidence and docs, 1 | One: the recovery guide said every failed import marks its audit `failed`, but a preparation failure leaves it `started` | The guide splits preparation failures from stream and finalize failures, and the architecture limits its rollback sentence to the latter. Nits adopted: 7 sanction types; the evidence that predates 6.3a named; the `s6-fault` harness failure explained; the migration-role and Decision 13 wording; the Phoenix error text; the harness JSDoc |
| Broad evidence and docs, 2 | None | One optional wording point adopted ("a file refused before streaming") |

Accepted limitation: a plain, uncompressed `.jsonl` card file cut exactly at a line break is undetectable and imports as fewer cards. Scryfall serves only `.jsonl.gz`, which the trailer check covers.

Closeout: no further material feedback in any lane.

## Verification Evidence

### Task 7.1 Verification Evidence

**Scenario verification (2026-11-21).** Four independent read-only reviewers mapped every in-scope scenario to target tests, harness evidence, or a Decision 1 handoff:

| Scope | Scenarios | Proved | Partial | Gap | Handoff |
| --- | --- | --- | --- | --- | --- |
| `catalog-management` ADDED, the thirteen handed-over ingestion scenarios (seven + six), `identity-and-access` MODIFIED, and the two baseline administrator scenarios | 51 | 50 | 1 | 0 | 0 |
| `analytics-and-operations` ADDED, plus the 36 baseline operations scenarios (freshness, refresh, audits, signals, persistent work, diagnostics) | 75 | 61 | 13 | 0 | 1 |
| `modern-dotnet-platform` and `delivery-and-operability` | 61 | 46 | 14 | 1 | 0 |
| `public-api` delta and its six baseline items, and `vue-frontend-application` | 37 | 34 | 3 | 0 | 0 |

The MODIFIED, RENAMED, and REMOVED blocks keep the baseline text they carry, and their names match the main specs. The reviewers also found three spec-text defects, which are fixed: the handed-over count ("thirteen", not twelve), the Decision 1 identity sentence, and the pricing-trigger wording. The per-scenario reports were not kept.

**Proved-or-handed-off list.** Every scenario is proved, with one exception: the product-event and analytics-snapshot sources of "Diagnostic source fails" are handed off to `migrate-analytics`, as Decision 1 says. The product-access and usage parts of "Internal administrator opens the operator console" go to the same child. Four clauses are proved only in part, and each is accepted here:
- **"Diagnostic source fails", freshness reader.** The job reader is failed separately for refresh health and for card data. The freshness reader is one concrete reader shared by all three sections, so it cannot fail one section on its own.
- **"Run a schedule with no worker or a failing enqueue".** The command reports the first job in the partition with an id above its watermark. If another actor enqueues into the same partition while this fire's enqueue fails, the command reports that job as queued. That job does hold the partition, and the window is the enqueue itself.
- **"Start the worker before the readiness gate opens".** Proved on a pending database. A refused guard, shape, or credential audit closes the same gate, and its own tests cover it.
- **"Read the catalog without writing".** Every read operation on both transports is captured through the real read service. The transport host's readiness check is a stand-in, so readiness statements are not captured; the audit tables are inside the six-table digest.

**New proofs.** Four worktree lanes wrote disjoint files; the orchestrator applied each diff and reran its tests here.
- **Operations:**
  - five timed-out attempts with backoff against the literal `15 + 2^n` seconds, and the lifecycle events with their counts and safe fields;
  - a fifty-way `catalog.refresh` race that keeps the winner's arguments;
  - an `args_version` 2 job cancelled with no audit;
  - a job exactly seven days old kept, and a real `catalog_imports` link set null;
  - distinct catalog partitions and queues that coexist;
  - a worker started before the readiness gate opens, which starts no scheduler and claims no job until the gate opens in the same host.
- **Administrator surfaces and commands:**
  - no command except `run-schedule`, and no REST import, enqueues pricing;
  - a demoted administrator's retry and cancel are `403`;
  - an `operations.prune` job is `404 job-not-found` in the browser, and exit `2` on the command line while it still lists;
  - an unconfined `catalog-sync` file exits `2`;
  - a skipped snapshot does not make freshness fresh;
  - a failing job source degrades only its own section, with event `1584`;
  - `run-schedule` waits 60 seconds of its clock through `ICatalogJobsCommand`, and a holder created after the fire is never reported as reused.
- **Ingestion, shape, and persistence:**
  - preparation failures leave the catalog digest unchanged;
  - the local-file `1560` event names the file only;
  - a Phoenix upgrade keeps every row of the six tables and its `oban_jobs` links;
  - the ownership refusal beside an unreferenceable `oban_jobs`;
  - the shape-version gate for seed, snapshot, pricing, and signal;
  - `Operations` in the architecture boundary test, with a per-mode connection theory;
  - read-only statements on both transports.
- **Scripts:**
  - `stack.mjs verify` compares the SHA-256 of all four seed files, skipping names the target dockerignore re-excludes;
  - R1 reads readiness `not_ready` after the reset and `available` after the bootstrap;
  - F1 reads readiness `200`, with the same catalog state, while the worker is down;
  - negative drift tests for `schema.ts` and both OpenAPI documents. The `target-frontend` CI job now installs the .NET SDK, so these tests cannot be skipped there.

**Defects found and fixed.**
- A catalog state of `absent` or `incompatible` still let a pricing refresh write a `failed` audit and a signal evaluation write its row. Both now refuse first through `CatalogImportRefusedException.ThrowUnlessWritable`, with event `1563` and no row, as imports do. The pricing readiness spec bullet, Decisions 9 and 10, and `docs/architecture.md` now say so.
- "Diagnose a catalog shape refusal" needed the expected manifest version, so `migrate`'s catalog shape step now logs event `1210` with the object class and the manifest version, before the `1205`.
- A worker-start test read event `1614` before the worker had logged it. It now waits for the event.

**Validation (2026-11-21).**
- `pnpm target:validate` exits `0`: 356 unit and 1,982 integration tests (3 skipped), 769 frontend tests, 485 release e2e, 269 target-script tests, the image build, and the clean-volume stack gates. Those gates include "4 files byte-identical by SHA-256".
- After the review fixes:
  - the touched classes pass: the shape gate 6/6, run-schedule 6/6, pricing 35/35, signals 36/36, and the worker-start class three runs in a row;
  - the target-script tests pass 270/270.
- Stack runs: `s7-recovery-r1`, R1 passed all 17 checks, and `s7-fault-f1`, F1 passed all 23.

**Review.**

| Lane and round | Material findings | Incorporated change |
| --- | --- | --- |
| Implementation, 1 | One Medium: the pricing readiness text in the spec, the design, and the architecture said every not-ready refresh records a `failed` audit | The text now separates `not_ready` from a refused shape, and adds the signal step and a Decision 10 row. Lows adopted: three comments reworded; the gate tests assert the refusal and its `1563`; the seed hash skips dockerignored names; F1's cache wait is timed from the confirmed exit; the run-schedule bound is 180 seconds |
| Implementation, 2 | None | Lows adopted: the gate test summary drops "or skip"; the new text names catalog state `absent` or `incompatible`, which includes an unverified marker, rather than the shape. Accepted: the seed hash skips only the three dockerignored names that a person or tool would plausibly leave in the bundle |

Closeout: no further material feedback.
