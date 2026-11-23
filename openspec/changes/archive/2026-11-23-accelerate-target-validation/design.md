## Context

`pnpm target:validate` (`validate()` in `scripts/target/stack.mjs`) is the single target gate. It refuses to run while the target Compose project has containers, checks the reset guards, then runs every step one after another: tool restore, format, Release build, `dotnet test` for the solution, four EF Core pending-model checks, `frontend:check`, `frontend:e2e` (which itself stages a release with `vite build` and `dotnet publish`), `test:target-scripts`, the image build, and a clean-volume Compose start, `verify`, restart gates, and stop. It prints no timings.

A read-only analysis on 2026-11-23 measured about 23 minutes in total: 15m36s in the .NET tests and 6.0m in Playwright. The rest is build, checks, the image, and Compose.

Two harness facts drive most of that time:

- **xUnit.** In xUnit v3, a collection marked `DisableParallelization = true` runs after every parallel collection finishes, and alone. Six PostgreSQL collections carry that flag (`persistence-postgresql`, `collection-domain-postgresql`, `collection-shape-postgresql`, `catalog-operations-postgresql`, `catalog-shape-postgresql`, `catalog-read-postgresql`). Each is an `ICollectionFixture<PostgreSqlFixture>`, so each already owns a separate container. Within a collection, tests run one at a time, and most of them recreate the two cluster roles and the target database and rerun `migrate`. `persistence-postgresql` holds 277 test methods across `Persistence/`, `Http/`, `Accounts/`, and `Operations/`. `LegacyIdentityFixture`'s collection is already parallel.
- **Playwright.** `src/frontend/playwright.config.ts` sets `workers: 1` and `fullyParallel: false`, with two projects (`mobile-390`, `desktop-1440`). `e2e/support/stack.ts` starts one labelled PostgreSQL container and then, one server at a time, migrates a database, loads fixture SQL, and starts a web server for each of seven servers. Comments in `support/fixtures.ts` rely on the single worker: `signInAsKnownUser` counts the mails an address already has, requests one more, and reads that one, and stored sessions sign in once per project and server because the per-email mail cap (3 per 15 minutes by default) allows only a few sign-ins.

The machine running the gate has 14 host CPUs, and Docker Desktop gives its VM 10 CPUs and 16 GB, shared with whatever else the developer runs. Another session, the migration orchestrator, runs its own gates against the one target Compose project, so this change must not start that project without the Repository Owner's go-ahead.

## Goals / Non-Goals

**Goals:**

- Make the time per step and per xUnit collection visible on every run.
- Cut the wall-clock time of `pnpm target:validate` substantially, and record before and after timings per step.
- Keep the proof the same: the same tests, the same assertions, the same test counts, no new skips, and every failure still fails the gate.

**Non-Goals:**

- Cloning a template database instead of resetting and migrating per test. It needs its own proof that a clone equals a fresh `migrate` (schema dump, security snapshot, and marker), so it is deferred.
- Changing CI's job layout. CI already runs the backend, frontend, browser, and image jobs separately. It inherits the test-harness changes (collections, the e2e container's durability, workers) but not the local lane runner.
- Production code, the Compose topology, or the Compose database's durability.
- New dependencies.

## Decisions

### 1. Per-step timing and an xUnit collection report

`validate()` runs every step through one helper that prints `==> <step>` before and `<== <step> passed|failed in <m>m<s>s` after, and records each result. A closing summary table (step, lane, outcome, time, and the total wall-clock time) prints from a `finally` block, so a failed gate still shows where it stopped.

`dotnet test` gains `--report-xunit --report-xunit-filename xunit.xml --results-directory .tmp/validate/test-results --results-directory-layout per-module`. The fixed file name and per-module layout give exactly one report per test project at a known path; the default name is timestamped, so repeated runs would otherwise pile up reports. The xUnit v2 XML report lists each assembly and collection with `total`, `passed`, `failed`, `skipped`, and `time` attributes. A pure, exported `summarizeXunitReports(xmlTexts)` parses those attributes without a dependency and returns per-assembly totals and collections sorted by time. After the lanes, the gate prints each assembly's totals and the ten slowest collections, and names any test project whose report is missing. The report prints only when the test step ran; a gate that failed in the prefix has none. `stack.test.mjs` tests the parser and the duration formatting on fixed XML.

The gate empties `.tmp/validate/` before its first step, so no report, log, or lane result from an earlier run can be read as this run's.

Alternative considered: `--report-trx`. TRX has per-test times but no collection element, so it cannot answer "which collection is slow" without rebuilding the grouping.

### 2. A serial prefix, then three concurrent lanes

The prefix runs in the parent process with inherited output, in order:

1. `dotnet tool restore`
2. `dotnet format … --verify-no-changes`
3. `dotnet build src/backend/Grimoire.slnx -c Release`
4. `pnpm run frontend:check`
5. `pnpm --filter @grimoire/frontend run release:prepare` (`vite build`, `dotnet publish` of the server into `.tmp/target-release`, and staging)

Then the parent starts three lanes. Each lane is a child process, `node scripts/target/stack.mjs validate-lane <name>`, whose standard output and error go to `.tmp/validate/<name>.log`. Each lane runs its steps in order with the existing synchronous helpers and stops at its first failure. It rewrites its step results to `.tmp/validate/<name>.json` after every step, so a lane killed mid-run still reports the steps it finished; the parent reads the file for the summary only. A lane's outcome comes from the child's exit code and signal alone: a non-zero code or any signal is a failure, and a missing or unreadable results file is reported as a failure too, never as a pass.

| Lane | Steps | What it reads and writes |
| --- | --- | --- |
| `dotnet` | `dotnet test --solution … --no-build` with the report options; the four `has-pending-model-changes` checks with `--no-build` | Reads the Release build output; Testcontainers starts its own labelled containers on random ports |
| `frontend` | `pnpm --filter @grimoire/frontend run e2e` | Writes `.tmp/target-e2e`; reads `.tmp/target-release`; one labelled e2e container and servers on free ports |
| `stack` | `pnpm run test:target-scripts`; the image build; the clean-volume Compose start, `verify`, restart gates, and stop | The script tests are mocked except one OpenAPI drift test, which runs `dotnet msbuild … -t:GrimoireCheckOpenApiDocument` on the server project; that target has no `DependsOn` and writes to a temporary directory, not `obj/`. The image build reads the build context, which `Dockerfile.target.dockerignore` limits to sources (no `bin`, `obj`, `dist`, `.tmp`, or `node_modules`). The lane owns the `grimoire-target` project and port 4100 |

Two small cross-lane races remain and fail loudly rather than silently: the e2e harness's `freePort()` releases a port before a server binds it, while Testcontainers and Compose also bind ports, and two `dotnet` processes may both write to the shared NuGet HTTP cache. Neither changes what a passing run proves.

Why the prefix holds the publish: `frontend:e2e` today runs `release:prepare`, whose `dotnet publish` rebuilds into the same `bin/Release` and `obj` trees that `dotnet test --no-build` and the EF checks read. Running it once before the lanes removes that race, and the browser tests still run against a release staged from the current tree in the same gate run. The `frontend` lane therefore calls the `e2e` script, not `e2e:release`.

Why the prefix holds `frontend:check` (added in slice 3): its unit and component tests wait on short timeouts (Testing Library's one-second `findBy`), and the first combined-load run in task 4.5 timed one out while the parallel .NET collections loaded the machine. In the prefix it runs alone, for about 20 seconds of wall time.

The parent prints one line when each lane starts and finishes. When a lane fails, it prints the lane name, its log path, and the last 60 log lines. All lanes run to completion, and the gate fails if any lane fails. Letting the other lanes finish reports every failure in one run. Stopping them early would mean killing the `stack` lane mid-Compose, leaving a running stack behind.

The `validate-lane` subcommand is internal. Its `stack` lane repeats the containers-present refusal and runs the volume wipe, which already calls `guardDestructive()`, so a direct invocation keeps the same guards. Usage lists it as internal. `VALIDATE_STRIPPED_VARIABLES` are deleted in the parent before the lanes start, so the children inherit the clean environment.

Interrupting the gate (Ctrl-C) stops all lanes, as it stops the serial gate today. In both cases a stack the `stack` lane already started stays up until `pnpm target:stop`. That behavior is unchanged.

The current CPU budget is the main risk: the `dotnet` lane's containers, the `frontend` lane's seven servers and Chromium, and the image build all compete. Decision 7 says how that is measured.

### 3. Non-durable PostgreSQL in disposable test containers

The integration-test containers are already non-durable: Testcontainers.PostgreSql 4.16.0 adds `-c fsync=off -c full_page_writes=off -c synchronous_commit=off` to every container it builds, `PostgreSqlFixture` appends its own settings to that command, and `LegacyIdentityFixture` adds none. A running fixture container's command confirms it. So no integration-test gain comes from durability, and those fixtures do not change. Only the e2e container in `e2e/support/stack.ts`, a plain `docker run`, lacks the flags, and it gains the same three. These settings change only what survives a crash of the database server or its host. Commit visibility, isolation, locking, constraints, and WAL-based behavior that clients can observe are unchanged. No test crashes or restarts a PostgreSQL server: the only `StopAsync` calls stop application hosts. The containers are discarded after each run.

The Compose `target-db` keeps its defaults, because the restart gates prove that state survives a stack stop and start.

### 4. Parallel PostgreSQL collections, and a feature split of the Persistence collection

- The six collection definitions drop `DisableParallelization = true`, so they run beside each other and beside the in-memory collections, bounded by xUnit's default thread count.
- `persistence-postgresql` splits by feature into four collection definitions, each an `ICollectionFixture<PostgreSqlFixture>` with its own container:
  - `persistence-postgresql`: `Persistence/` and `Http/`;
  - `accounts-postgresql`: `Accounts/` except `Accounts/Provider/`;
  - `accounts-provider-postgresql`: `Accounts/Provider/`;
  - `operations-postgresql`: `Operations/`.

  Classes move by changing their `[Collection]` attribute only. If the baseline report shows a split badly unbalanced, a class may move between these four, and the final assignment is recorded in the evidence.

Why this is safe:

- Every collection already has a separate fixture instance and container, so no database, role, or `pg_stat_statements` view is shared.
- Quartz 4's scheduler repository belongs to the factory that built it (`QuartzSchedulerBuilder` builds a standalone factory per `OperationsScheduler`). Quartz's own message says a scheduler from a separate builder is not in another container's repository. So two hosts named `grimoire` in one test process do not see each other; `JobRecoveryPostgreSqlTests` already runs a web node and a worker node side by side in one process.
- The child-process tests (`WorkerProcessTests`, `PromoteAdminProcessTests`, `LegacyIdentityInspectionProcessTests`, `TargetWebReadinessPostgreSqlTests`, `ProviderClientsPostgreSqlTests`, `SchedulerRecoveryPostgreSqlTests`) each target their own collection's container or bind port 0.
- Two classes that will now run side by side set process-wide environment variables: `CrossRuntimeRejectionPostgreSqlTests` (`Accounts/`) and `ProviderClientsPostgreSqlTests` (`Accounts/Provider/`). Every variable name includes a fresh GUID, so neither can read the other's. Task 3.2 audits process-wide state (environment variables, static fields, the current directory, fixed file paths) as well as wall-clock assertions before the runs.

Classes that assert on wall-clock time stay in their collections unless the repeated runs in Decision 7 show a failure under load. Task 3.2 lists every such class before the runs; the known ones are `SchedulerRolesPostgreSqlTests`, `SchedulerEnlistmentPostgreSqlTests`, `AccountPasswordSettingsPostgreSqlTests` (a 250 ms to 7 s delay range), `CatalogJobsRunSchedulePostgreSqlTests`, and `CatalogWriteLockPostgreSqlTests` (200 ms waits). A class that fails under load moves to a fifth collection, `realtime-postgresql`, which keeps `DisableParallelization = true` and runs alone after the parallel phase. Every one of these classes uses `PostgreSqlFixture`, so the move changes only its `[Collection]` attribute. The evidence records which classes moved.

### 5. Playwright on four workers

- **Workers.** `playwright.config.ts` sets four workers locally, two when `CI` is set (CI's runners have 4 vCPUs and also host the seven servers), and one in external mode (`GRIMOIRE_E2E_BASE_URL`), whose stack this harness cannot reconfigure. `fullyParallel` stays `false`, so the tests in one file still run in order in one worker. `accessibility-matrix.e2e.ts`, the largest file, uses `test.describe.configure({ mode: 'parallel' })`. The audit found no order dependency in it: no shared `let`, no `beforeAll`, only a per-test `beforeEach`. `retries` stays `0`.
- **Limits.** Every server except `rate-limited` gets raised `AccessRequestsPerMinute` and `AccessRequestMailsPerEmail`. With several workers, all from 127.0.0.1, the per-IP limit of 10 a minute and the per-email cap of 3 per 15 minutes would otherwise refuse or silently drop ordinary sign-ins: each worker process signs in each known account once per project. Today only `accounts` and `providers` raise the per-IP limit, and no server raises the per-email cap. `rate-limited` keeps its low per-IP limit and the default per-email cap, and the `429` tests stay on it. The Compose restart gates still prove the default limits on a real stack.

  The other per-client limits stay at their defaults, because the audit counted the suite's peak use of each on its busiest server and found headroom:

  | Limit | Default | Peak use |
  | --- | --- | --- |
  | `PasswordSessionsPerMinute` | 10 | no password sign-in outside its own test |
  | `ExternalStartsPerMinute` | 20 | 6 on `accounts` |
  | `ExternalApprovalPreviewsPerMinute` | 10 | 2 on `accounts`; already raised on `providers` |
  | `TokenRequestsPerMinute` | 30 | about 11 on `accounts` |

  Task 4.4's runs would expose a miscount as a `429`.
- **Known accounts.** `signInAsKnownUser` takes a cross-worker lock per server and address around "count mails, request one, read the next", so two workers never claim the same link.
- **Singleton jobs.** The seed-refresh and pricing-refresh jobs are each one live job per server: a repeat queue returns the existing job, and no worker runs it. Tests that queue, inspect, or cancel them share a lock named `admin-jobs`, held for the whole test:
  - the first three tests in `admin.e2e.ts`: seed refresh and cancel, declined cancel, and pricing refresh;
  - the matrix rows "cancel confirmation open", "retry confirmation open", and "job ineligible".
- **The lock helper.** A lock is an atomic `mkdir` under `.tmp/target-e2e/locks`, polled every 100 ms and released in `finally`. Before each poll, a waiting test raises its own timeout (`testInfo.setTimeout`) by the time waited, so waiting never uses up the 30-second budget. A lock older than 120 seconds is broken by renaming it first, so only one waiter can break it: no locked test runs that long, so only a crashed worker leaves one. `startStack` empties the lock directory before the servers start.
- **Stored sessions** stay cached per worker. The raised per-email cap covers the extra sign-ins.

Four workers is the starting point. The final local count is the largest that passes the combined-load runs in Decision 7 without a flake, and the evidence records it.

### 6. Start the seven e2e servers concurrently

After the cluster SQL, `startStack` chooses all seven ports, then prepares each server in its own async task: `migrate`, load the catalog-state and collection fixture SQL, `promote-admin` where planned, spawn the web server, and wait for readiness. `Promise.allSettled` waits for all seven, so no task spawns a server after teardown, and every failure is reported. Each server already has a separate database, so the tasks share only the container. `startStack` uses new async variants of `runTarget` and `psql` (`spawn` with collected output) so the tasks overlap. The exported seeding helpers (`seedExternalIdentity`, `seedConfirmedUser`, `seedExternalApproval`, `seedAuthorizationClient`, `ageAuthentication`) keep the synchronous `psql`, because specs call them without `await`. One failure rejects the whole start, and the existing teardown stops every spawned server and removes the container.

### 7. Evidence and acceptance

Measurement runs on this machine, recorded with the date and noted as noisy because Docker's VM is shared.

- **Baseline (before any change).** The serial steps without Compose: `dotnet test` with the xUnit report, the four EF checks, `frontend:check`, `frontend:e2e`, `test:target-scripts`, and the image build under a separate tag (`grimoire-target:accel-measure`), so the shared `grimoire-target:local` tag that the orchestrator's stack uses is untouched. Compose-phase time comes from the 2026-11-23 analysis until a full gate run.
- **Per slice.**
  - Slice 2 runs the integration tests three times. Each run must have the same per-assembly totals as the baseline, zero failures, and no skip the baseline lacked. The per-collection times are recorded.
  - Slice 3 runs the browser suite three times with the same totals and no failures or flakes (a flaky retry counts as a failure; `retries` stays `0`).
  - Slice 1 runs the `dotnet` and `frontend` lanes concurrently, as the gate will, at least twice.
- **Combined load.** After slice 3, the `dotnet` and `frontend` lanes and the image build (under the `accel-measure` tag) run concurrently three times with zero failures, the baseline totals, and no new skips. This is the closest local stand-in for the gate that does not start Compose, and the Playwright worker count is chosen from these runs.
- **CI.** CI would run the same harness changes on 4-vCPU runners within 30-minute job timeouts, but nothing in this program is pushed: the remote has had no runs since 2026-03-26 (orchestrator, 2026-11-23). CI evidence is recorded as not run, with that reason, and acceptance rests on the local evidence above. The Playwright config still uses two workers when `CI` is set, so a future CI run does not start at the local count, and task 4.4 runs the browser suite once with `CI=1` to exercise that path. xUnit's collection parallelism is not capped for CI's 4 vCPUs, where about ten PostgreSQL containers would run at once. That is an accepted risk while CI does not run, and the place to add `--max-threads` if it ever does.
- **Whole gate.** One full `pnpm target:validate` run after the last slice, with timings per step and per lane. It starts the shared target Compose project, so it runs only after the Repository Owner says go, at a time the orchestrator is not using that project. Until then, the change is ready to archive except for that recorded run.

### 8. Slices, ownership, and archive

- Slice 1 (Decisions 1 and 2): `scripts/target/stack.mjs`, `scripts/target/stack.test.mjs`, and `docs/development/target-development.md`.
- Slice 2 (Decision 4): the integration-test collection definitions and attributes.
- Slice 3 (Decisions 5 and 6): `src/frontend/playwright.config.ts`, `src/frontend/e2e/support/*`, and the specs that need a lock. The e2e container's durability flags (Decision 3) land here too, because the file belongs to this slice.
- Slice 4 (Decision 9): `PostgreSqlFixture.cs`, `TargetServices.cs`, and `TargetWebReadinessPostgreSqlTests.cs` under `tests/Grimoire.Server.IntegrationTests/Persistence/`, `Accounts/CrossRuntimeArtifacts.cs`, and `Collection/CollectionCatalogReplacementPostgreSqlTests.cs`.

One contributor (this change's session) owns every file and commits each slice with its implementation, evidence, and task ticks together, as one signed commit on the change branch.

The umbrella's shared-file rule (`openspec/changes/modernize-grimoire-platform/design.md`, "Shared generated files") covers `stack.mjs`, the e2e harness, and shared test project files, and allows one editor at a time. This change edits them only inside an exclusive edit window the orchestrator assigns: no migration child edits them until this branch merges.

**Edit window (assigned by the orchestrator, 2026-11-23).** The window runs from that date until this branch is merged or abandoned. It covers exactly these:

- `scripts/target/stack.mjs`
- `src/frontend/e2e/support/stack.ts` and `src/frontend/e2e/support/fixtures.ts`
- `src/frontend/playwright.config.ts`
- `src/frontend/e2e/admin.e2e.ts` and `src/frontend/e2e/accessibility-matrix.e2e.ts`
- the existing `[Collection]` and `[CollectionDefinition]` attributes and definitions in the integration tests

**Edit window extension (assigned by the orchestrator, 2026-11-23, for slice 4).** It covers `PostgreSqlFixture.cs` and `CrossRuntimeArtifacts.cs`, plus `TargetServices.cs` and `TargetWebReadinessPostgreSqlTests.cs`, which the plan review showed it needs, and `CollectionCatalogReplacementPostgreSqlTests.cs`, which the first pooled run showed it needs, plus `LegacyIdentityFixture.cs`, `Catalog/Ingestion/CatalogImportDatabase.cs`, and `Persistence/TargetDatabaseGuardPostgreSqlTests.cs` if review needs them. Two cleanup lanes that will touch these files, the database-model lane and the mechanical renames, start only after slice 4 lands, or rebase onto it.

**Edit window extension (task 4.5, 2026-11-23).** `src/frontend/e2e/accounts.e2e.ts`, for the one-line race fix the first combined-load runs found. No other contributor was editing it; this record and the orchestrator notice came with the fix rather than before it.

Editing any further shared file, such as another spec that turns out to need a lock, needs an extension of the window, recorded here, before the edit. `scripts/target/stack.test.mjs` and `docs/development/target-development.md` are not shared files, and this change's own artifacts are its own. Migration lanes may still add integration-test classes: a pure one uses no collection, and a database-backed one joins an existing collection by its current name. When this branch rebases, it moves any such class into the new layout. The orchestrator holds analytics Slice 3's edit to the e2e fixture loader until this branch merges, or coordinates it first. Slices 1 and 2 land first to keep the window short.

**Base ref.** Each slice rebases onto `refs/heads/main`, which the orchestrator keeps equal to the migration branch tip after every commit. If a rebase brings in new tests, the baseline totals are measured again before comparing.

The change is enduring: it modifies the `delivery-and-operability` gate requirement, so it archives with normal spec sync.

### 9. Pooled test connections (slice 4)

**Problem (measured).** `PostgreSqlFixture.BuildConnectionString` sets `Pooling = false` on every connection string it hands out, including the ones the application under test reads from configuration. So every database call in every test opens a new TCP connection. Each closed connection holds a macOS ephemeral port in TIME_WAIT for 30 seconds, out of 16,384 ports. The integration tests alone peaked at 13,107 such ports, and two combined-load attempts ran out (Verification Evidence, "Combined Load Blocked by Port Exhaustion"). Production pools by default, so the unpooled tests also run the application unlike production.

**Change.** The fixture's connection strings pool, as production's do.

- **A new pool key per reset.** Each string's `Application Name` becomes `grimoire-integration-<generation>`. The generation is a counter the fixture increments at each reset. A reset's `DROP DATABASE … WITH (FORCE)` kills every backend on the target database, so a pool that held one must never be handed out again. A new key per reset covers the strings the fixture builds and the strings tests derive from them after the reset with `NpgsqlConnectionStringBuilder`, with no edit to those tests. No `pg_stat_activity` filter in the suite matches on the old `grimoire-integration` name.
- **Idle connections close after about 30 seconds.** The strings set `Connection Idle Lifetime` to 30 seconds instead of Npgsql's 300. A pool that nothing clears, such as one for a string a test derived, then lets its idle sessions go soon, so idle sessions cannot pile up against the container's 100-connection limit.
- **Clear the recorded pools before a drop.** The fixture records every string it builds, in a thread-safe set it keeps for its whole life; tests read the string properties from parallel tasks. Before a reset or `RestoreTargetCopyAsync` drops a database, it clears every recorded pool with `NpgsqlConnection.ClearPool`, so their sockets close at once. Clearing a pool with no connections costs a lookup. The set keeps old strings because a test may hold a string from before a reset, such as a settings dictionary, and open it again afterwards.
- **Session-counting proofs see no idle pooled sessions.** Two code paths count sessions, and an idle pooled connection keeps its backend open:
  - Production's opt-in check (`TargetDatabaseGuard`, run by `PlatformMigrationRunner` for an adopt or restamp) refuses while any other client session is on the database. Production runs an opt-in as a one-shot process with nothing pooled. Every test opt-in run goes through the test helper `TargetServices.MigrateAsync`: the fixture's `MigrateAsync` delegates to it, and `TargetDatabaseGuardPostgreSqlTests` and `CrossRuntimeRejectionPostgreSqlTests` call it directly with settings for a restored copy. The helper calls `NpgsqlConnection.ClearAllPools()` before a run whose arguments carry an opt-in identity. That clears pools for strings no fixture recorded, such as the readiness check's web-role pool on a restored copy. In other collections it closes only idle connections; a busy one closes when it returns to its pool. The opt-in tests are a few dozen, so the reconnects this causes elsewhere are negligible. No test runs an opt-in in a child process against a real database; `TargetProcessFailureBoundaryTests` passes the flag only with unreachable connection strings.
  - `CrossRuntimeArtifacts.WaitForIdleAsync` polls `pg_stat_activity` until no client remains. It calls `NpgsqlConnection.ClearAllPools()` before each poll, because the code under test may open and close connections while it waits, and polls every 250 ms instead of 50 so that the clearing does not churn other collections' idle connections. It has four callers.

  Clearing a pool closes its idle connections only, so a connection a test holds open on purpose, such as the other session in `OptInIsRefusedWhileAnotherSessionIsConnected`, stays open.
- **Session state outlives `Close()`.** Closing a pooled connection returns it to the pool. Npgsql resets its session state with `DISCARD ALL` only when the connection is next used, so a session-level advisory lock taken on it stays held. `TargetWebReadinessPostgreSqlTests.HeldMigrationLockKeepsTheGateClosedUntilReleased` releases the migration lock by closing its holder, so the holder's string sets `Pooling = false`. Transaction-level locks are unaffected, because Npgsql rolls back an open transaction when a connection returns to the pool. A search of the suite finds no other session-level lock, temporary table, or `SET` that a test releases by closing.
- **Role settings reach new sessions only.** `ALTER ROLE … SET` applies when a session starts, so a pooled session keeps the old value. `CollectionCatalogReplacementPostgreSqlTests.UpdateRacingAReplacementThatDeadlocksEndsInOneSerialOrder` sets the web role's `deadlock_timeout` and then needs the mutation to open a session with it, so it calls the fixture's `ClearPools()` after the change. The first pooled run found this; no other test changes a role or database setting that a session reads.
- **Unchanged.**
  - Production code.
  - `PlatformMigrationRunner`'s dedicated lock connection, which stays unpooled as in production.
  - The `NpgsqlDataSource` pools in `CatalogReadTestHost` and production's legacy read connection, which `ClearPool` cannot see. Each is disposed with its test or guard.
  - The cluster-administrator string for `postgres`, which pools too, since that database is never dropped.
  - `LegacyIdentityFixture`, `CatalogImportDatabase`, and `TargetDatabaseGuardPostgreSqlTests` keep their own `Pooling = false` strings.

**Acceptance.**

- Three integration-test runs with the baseline totals, zero failures, and no new skips. The baseline is measured again on the slice's base, because main removed Phoenix after slice 3.
- Each run samples, once a second, the host's TIME_WAIT count and the highest client-backend count in any test container. The peaks are recorded against the 13,107 TIME_WAIT baseline and the 100-connection limit.
- Any further test that needs a change is named in the evidence.
- The combined-load runs (task 4.5) then run on top.

The thread cap the owner first chose is not added unless the pooled peak is still near the limit.

## Risks / Trade-offs

- **[CPU contention causes timeouts]** → Measured by the combined-load runs in Decision 7. The levers, in order, are fewer Playwright workers, a serial real-clock collection, and moving the image build after the `frontend` lane's browser tests. Each lever is recorded if used.
- **[A shared-state hazard the audit missed]** → Three clean repeated runs for each slice, and `retries: 0`, so a flake fails the run instead of hiding.
- **[Lane logs hide output that used to stream]** → The parent prints each lane's start, finish, and log path, and on failure the log's tail.
- **[Merge conflicts with migration slices that edit the same shared files]** → Edits stay small and local. The orchestrator rebases before merging.
- **[Non-durable test databases mask a durability bug]** → No test relies on crash recovery, and the Compose database, which the restart gates exercise, stays durable.

## Migration Plan

No migration. Developers run `pnpm target:validate` as before, with `.tmp/validate/` as a new output directory, which `.tmp/` already ignores. Rollback is a revert of the slice commits.

## Open Decisions

None. The final Playwright worker count and the real-clock collection placement are measured outcomes, bounded by Decisions 4 and 5.

## Plan Review Evidence

### Round 1 (2026-11-23)

**Lane:** one independent reviewer covering scripts, test harnesses, governance, and the spec delta, with a separate read-only audit of the e2e specs for shared state under parallel workers. **Result:** five material and six minor findings. All were checked against the source and incorporated.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| M1 | Material | Editing `stack.mjs` and the e2e harness on a side branch breaks the umbrella's one-editor shared-file rule | Decision 8 records the exclusive edit window the orchestrator assigned on 2026-11-23, its exact files, the rule for new test classes, and the base ref `refs/heads/main`, with a baseline remeasure after any rebase that adds tests; task 1.4 |
| M2 | Material | Stale reports and lane results in `.tmp/validate/` could be read as this run's; the default xUnit report name is timestamped | Decision 1 empties the directory, fixes the report name with a per-module layout, and flags a missing report; Decision 2 decides lane outcomes from exit code and signal only |
| M3 | Material | The timing scenario demanded a collection report even when the gate fails before tests run; the requirement said "per-collection" while the design prints the ten slowest | The delta scopes the report to runs whose test step wrote reports and names per-assembly counts and the slowest collections |
| M4 | Material | No run tested the combined CPU load of all harness changes before the one owner-gated gate run | Decision 7 and task 4.5: three combined-load runs (both lanes and the image build) choose the worker count |
| M5 | Material | No CI evidence on CI's 4-vCPU runners | Two Playwright workers when `CI` is set. The orchestrator confirmed that nothing in this program is pushed, so task 6.2 records CI as not run, with the reason, and acceptance rests on the combined-load and whole-gate local evidence |
| m1 | Minor | The real-clock fallback covered only `Operations/` classes | Decision 4 lists the known wall-clock classes across collections; any may move to the serial `realtime-postgresql` collection |
| m2 | Minor | Lock waits count against the 30-second test timeout | Decision 5 adds the wait to the test's timeout |
| m3 | Minor | Other per-client limits were not considered | Decision 5's table records each limit's default and peak use |
| m4 | Minor | The proposal said `accounts` already raises the per-email cap | Corrected: only `accounts` and `providers` raise the per-IP limit, and none raises the per-email cap |
| m5 | Minor | Three references cited Decision 6 for measurement | Now Decision 7 |
| m6 | Minor | The lane table omitted the script tests' `dotnet msbuild` drift check and the `freePort()` race | Added to Decision 2 |

The e2e audit added three facts, now in Decision 5:

- the matrix rows "cancel confirmation open", "retry confirmation open", and "job ineligible" share the singleton seed-refresh job with the admin tests;
- external mode needs one worker;
- the mail preview holds 500 messages, which the suite does not approach.

### Round 2 (2026-11-23)

**Lane:** the same reviewer, rechecking the Round 1 revision and the orchestrator's answers on the edit window and CI. **Result:** every Round 1 finding is resolved, and the handling of M1 and M5 is sound. There is one new material finding and seven minor ones, all checked against the source and incorporated.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| N1 | Material | Testcontainers.PostgreSql 4.16.0 already starts every container with `fsync=off`, `full_page_writes=off`, and `synchronous_commit=off` (confirmed in its string table and a running fixture's command), so the fixture edits would do nothing and any gain would be misattributed | Proposal, Decision 3, Decision 8, and task 3.1: the fixtures do not change; only the e2e container gains the flags |
| m1 | Minor | The matrix row is named "retry confirmation open" | Exact names used |
| m2 | Minor | Making `psql` async would race the exported seeding helpers that specs call without `await` | Decision 6 uses separate async variants inside `startStack` only |
| m3 | Minor | A lane killed by a signal would lose its finished steps' times | Decision 2 rewrites the results file after every step |
| m4 | Minor | Two classes that will run side by side set process-wide environment variables | Decision 4 records them (GUID-named, so independent); task 3.2 audits process-wide state |
| m5 | Minor | The window named only two spec files | Decision 8 requires a recorded extension before editing any further shared file |
| m6 | Minor | The `CI` worker path is never exercised; xUnit parallelism is uncapped on CI | Task 4.4 runs the suite once with `CI=1`; Decision 7 records uncapped xUnit parallelism on CI as an accepted risk |
| m7 | Minor | `parseArguments` rejects the `validate-lane <name>` positional argument | Task 2.2 names the parser change and its test |

### Round 3 (2026-11-23)

The same reviewer rechecked N1 and m1–m7 against the source. All are fixed, and the revision added no new hazard. Two wording nits were fixed: the Slice 2 heading no longer mentions durability, and Decision 3 says `LegacyIdentityFixture` adds no settings of its own.

Closeout: no further material feedback.

### Slice 4, Rounds 1 and 2 (2026-11-23)

**Lane:** an independent reviewer read Decision 9 and tasks 5.x against the fixture, every derived connection string, every `pg_stat_activity` and `pg_terminate_backend` user, and production's session checks. **Round 1:** three material findings and five minor ones, all incorporated.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| M1 | Material | Opt-in runs that call `TargetServices.MigrateAsync` directly (`TargetDatabaseGuardPostgreSqlTests`, `CrossRuntimeRejectionPostgreSqlTests`) would skip a fixture-only hook and be refused for the test's own idle pooled sessions | The helper `TargetServices.MigrateAsync` clears all pools before any opt-in run |
| M2 | Material | `HeldMigrationLockKeepsTheGateClosedUntilReleased` releases a session advisory lock by closing a connection; a pooled close keeps the lock until the connection is next used | The holder stays unpooled; Decision 9 explains why |
| M3 | Material | The design named only the fixture's `MigrateAsync` as the opt-in entry point | Decision 9 lists every entry point |
| m1 | Minor | Forgetting recorded strings misses a string a test reuses after a reset; property reads come from parallel tasks | Strings are kept for the fixture's life in a thread-safe set |
| m2 | Minor | Clearing once before the idle wait misses connections the code under test closes while it waits | Clear before each poll |
| m3 | Minor | Idle sessions could add up toward the container's 100-connection limit | 30-second idle lifetime; acceptance samples the peak client-backend count |
| m4 | Minor | `NpgsqlDataSource` pools are invisible to `ClearPool` | Listed as unchanged, disposed with their owner |
| m5 | Minor | Exposed tests were left for the runs to find | Named in task 5.2 |

**Round 2:** the same reviewer confirmed every opt-in run goes through the helper, that clearing before the provider is built is early enough, and that the edit window covers every edited file. Minor: clearing all pools every 50 ms while waiting would churn other collections' idle connections. The wait now polls every 250 ms. Closeout: no further material feedback.

## Implementation Review Evidence

### Slice 1 (2026-11-23)

**Lane:** one independent reviewer of the `stack.mjs`, `stack.test.mjs`, and documentation diff. **Result:** no material findings. The reviewer confirmed these points:

- every serial step still runs once;
- the browser tests run against a release staged in the same gate run;
- the guards still come first;
- every failure path exits non-zero;
- the per-module report path matches `TEST_PROJECTS`.

All five minor findings were fixed:

| # | Finding | Change |
| --- | --- | --- |
| 1 | The ordering test passed even with the `rmSync` call removed | The test asserts refusal, then emptying, then the prefix, each present |
| 2 | Lane outcomes were tested only by matching source text | `runLane` takes an `argv` and output directory, so behavioral tests can run children that exit 0, exit 3, and kill themselves with `SIGTERM`; `collectLaneResults` is extracted and tested with missing, torn, and empty results files |
| 3 | `docs/operations/target-operations.md` said only reset, validate, and restart-gates delete the volumes | It names `validate-lane stack` too |
| 4 | A direct `validate-lane frontend` kept `GRIMOIRE_E2E_BASE_URL` | `validateLane` strips the same variables, and the doc says so |
| 5 | A failure while printing the test report could hide the gate's outcome; assembly `errors` were not shown | The report is printed inside a `try` that only warns, and the assembly line shows `errors` |

### Slice 2 (2026-11-23)

**Lane:** one independent reviewer of the 32-file collection diff and the evidence. **Result:** no material findings. The reviewer confirmed these points:

- all 33 classes of the old `persistence-postgresql` are in the collections Decision 4 names;
- exactly six definitions dropped `DisableParallelization`, and each new definition owns a `PostgreSqlFixture`;
- the fixture holds only constants and thread-safe lazy statics;
- environment-variable names are GUID-unique, temporary paths are unique, Data Protection keys live in each container's database, and each Quartz scheduler has its own factory;
- the four split collections hold 466 tests;
- no document still calls the collections serial.

| # | Finding | Change |
| --- | --- | --- |
| 1 | The real-clock list missed classes its own search terms match | The list in the Slice 2 evidence is complete |
| 2 | `WorkerProcessTests` can now meet another listener on the port it checks is closed | Recorded as an accepted rare risk; fixing it would edit test code outside this slice |
| 3 | Decision 4's child-process list was incomplete | It names all six |

### Slice 3 (2026-11-23)

**Lane:** one independent reviewer of the five `src/frontend` files, the guide row, and the evidence. **Result:** one material finding, now fixed. The reviewer confirmed these points:

- only the five window files changed under `src/frontend`;
- no assertion was weakened and no test was added, removed, or skipped;
- every sign-in of a known address goes through the lock;
- every queue or cancel of a singleton job holds `admin-jobs`;
- test data is unique per call, and each per-client limit stays under its default;
- each spawned server joins the teardown list at once;
- the server URLs are set before the workers start, and the synchronous seed helpers still work;
- the mail preview peaks at about 200 messages a server.

| # | Finding | Change |
| --- | --- | --- |
| 1 (material) | `withLock` raised the timeout only after it got the lock, so a long wait could still time the test out | Before each poll, the timeout rises by the time waited |
| 2 | Two waiters could both break one stale lock | Breaking renames the lock to a unique name first, so a second waiter's rename fails |
| 3 | All seven ports are now held between choice and bind for longer | Accepted: a collision fails loudly, naming the server's log. Decision 6 says the ports are chosen first |
| 4 | A broken pipe on psql's input could hide psql's error, and only the first of several server failures was reported | The input stream ignores write errors, so the exit status and stderr report the failure, and two or more failures raise one `AggregateError` naming each |
| 5 | Decision 6 said `Promise.all` | It says `Promise.allSettled` |
| 6 | External mode does not empty the lock directory | Accepted: external mode runs one worker, and its `@not_ready` specs take no lock |

The first combined-load run (task 4.5) then found one more problem, outside the reviewed files: under the parallel .NET collections, a Vitest component test's one-second `findBy` timed out in `frontend:check`. `frontend:check` moved from the `frontend` lane to the serial prefix (Decision 2), and `stack.test.mjs` asserts the new prefix.

**Rereview** of the fixes and the prefix move: no material findings. The lock's deadline now stays ahead of its wait. The prefix and lanes still run 14 distinct steps, each once, and no lane reads `src/frontend/dist`, so nothing writes it while the lanes run. One rare gap remains and is accepted: after a crash, a waiter that judged the lock stale could rename a lock another waiter had just taken. The slice 1 lane timings predate the prefix move and are history.

### Slice 4 (2026-11-23)

**Lane:** an independent reviewer read the slice's diff, searched the suite for behaviour pooling changes (session state, role settings, session counts, terminated backends, template copies), and checked the design, tasks, and evidence against the code. **Result:** no material findings. Six minor ones:

| # | Finding | Change |
| --- | --- | --- |
| 1 | `ClearAllPools()` closes the test's sessions a few round trips before the opt-in check reads `pg_stat_activity`, and a backend leaves that view asynchronously, so a `DatabaseBusy` refusal is possible under heavy load | Watched in the combined-load runs (task 4.5); a short bounded wait after clearing is added only if it appears |
| 2 | The speed-up is 14–19%, not 15–19% | Fixed |
| 3 | The port reduction is 87% against 11,591 | Fixed, with 88% against 13,107 |
| 4 | The proposal's Impact list missed three edited files | Fixed |
| 5 | "Never handed out again" holds only for strings built or derived after a reset | Narrowed in the proposal, Decision 9, and the fixture comment |
| 6 | Npgsql prunes on a 10-second interval, so idle connections close after about 30 seconds | Fixed |

Closeout: no further material feedback.

### Whole Change (2026-11-23, task 6.3)

**Lane:** an independent reviewer checked the implementation on main against the delta spec's requirement and every scenario, compared every slice's test diffs for removed, skipped, or narrowed checks, recomputed the evidence from the raw lane JSON and xUnit reports of `16c7a55`, and checked the spec widening, the archive mode, the docs, and the repository rules. **Result:** no material findings. The spec widening is needed, since slice 4's pooling falls outside the original "only … may change" list, and the MODIFIED text matches main, so normal sync is clean. Five minor findings:

| # | Finding | Change |
| --- | --- | --- |
| m1 | `TEST_PROJECTS` omits `Grimoire.GameRules.Tests`, so a missing report from it would not be named | Deferred to the orchestrator, who holds `stack.mjs` now; recorded in "Whole Gate" |
| m2 | The JobLifecycle fix named no commit and hid an assertion change | Names `16c7a55` and the dropped `Assert.NotEmpty` |
| m3 | The count explanation misattributed the GameRules project and hid the deleted tests | Says what `7b33ef2` and `16c7a55` each did |
| m4 | Task 6.1's owner go-ahead condition was not addressed | Explained: this session did not start the stack |
| m5 | The prefix times and total are not in the saved evidence | Noted as the relayed console summary |

Closeout: no further material feedback.

## Verification Evidence

### Baseline (2026-11-23, task 1.3)

These are the serial non-Compose steps of `validate()` at `5048534`, run one after another on this machine. The image build used the `grimoire-target:accel-measure` tag. The orchestrator's sessions shared the machine, so treat the times as approximate.

| Step | Time | Result |
| --- | --- | --- |
| `dotnet format --verify-no-changes` | 12s | passed |
| `dotnet build -c Release` (incremental) | 4s | passed |
| `dotnet test --solution … --no-build` | 16m43s | `Grimoire.Server.IntegrationTests`: 2,334 tests, 2,331 passed, 0 failed, 3 skipped; `Grimoire.Server.Tests`: 379 tests, 379 passed, 0 skipped |
| four EF pending-model checks | 3s | passed |
| `frontend:check` | 15s | passed; vitest 864 tests |
| `frontend:e2e` (including `release:prepare`) | 6m06s | 547 passed, 1 skipped |
| `test:target-scripts` | 3s | passed |
| image build (warm BuildKit cache) | 11s | passed |
| **Total, excluding Compose** | **about 23m40s** | |

The Compose start, `verify`, restart gates, and stop were not run: they need the shared target project. Their time comes from the first whole-gate run in task 6.1.

Integration-test time is almost all in the six serial PostgreSQL collections, which run one at a time after the parallel phase. Together they take 865s of the 1,001s the assembly reports.

| Collection | Time | Tests |
| --- | --- | --- |
| `persistence-postgresql` | 585s | 466 |
| `catalog-operations-postgresql` | 128s | 140 |
| `collection-domain-postgresql` | 73s | 84 |
| `catalog-shape-postgresql` | 40s | 66 |
| `collection-shape-postgresql` | 24s | 40 |
| `catalog-read-postgresql` | 15s | 85 |

The parallel phase's slowest collection is `TargetHealthEndpointTests` (125s, 12 tests), so about 2 minutes is a floor that collection parallelism alone does not lower.

Within `persistence-postgresql`, the planned split sums to:

| Planned collection | Time | Tests |
| --- | --- | --- |
| `operations-postgresql` | 230s | 74 |
| `accounts-postgresql` | 210s | 214 |
| `accounts-provider-postgresql` | 74s | 67 |
| `persistence-postgresql` (`Persistence/` and `Http/`) | 72s | 111 |

This is balanced enough to keep the Decision 4 split unchanged.

### Slice 1: Concurrent Lanes (2026-11-23, task 2.4)

Each run did the prefix, then the `dotnet` and `frontend` lanes at once, without Compose. Both runs used `5048534` plus the slice 1 diff, on a warm tree.

| Run | Prefix | `dotnet` lane | `frontend` lane | Lanes, wall | Total |
| --- | --- | --- | --- | --- | --- |
| 1 | 15s | 16m17s (tests 16m14s) | 6m23s (check 19s, Playwright 6m04s) | 16m17s | 16m32s |
| 2 | 14s | 16m05s (tests 16m02s) | 6m23s (check 18s, Playwright 6m05s) | 16m05s | 16m19s |

Both runs had the baseline totals. The integration tests had 2,334 tests: 2,331 passed, 3 skipped, 0 failed. The unit tests had 379 passed. Playwright had 547 passed and 1 skipped. Running Playwright beside the .NET tests did not slow either.

On the same steps, the baseline's serial total was about 23m40s. Running the lanes concurrently hides the frontend lane entirely, so the gate now waits on the .NET tests, which slice 2 targets. The `stack` lane (script tests, image build, Compose) also runs within the `dotnet` lane's time; task 6.1 measures it.

### Slice 2: Parallel PostgreSQL Collections (2026-11-23, tasks 3.1 to 3.3)

**Durability (task 3.1).** A running fixture container's command was `-c fsync=off -c full_page_writes=off -c synchronous_commit=off -c allow_system_table_mods=on -c autovacuum=off -c shared_preload_libraries=pg_stat_statements`. Testcontainers.PostgreSql 4.16.0 adds the first three, and `PostgreSqlFixture` adds the rest. The fixtures did not change.

**Shared-state audit (task 3.2).** Before the runs, every database-backed class was searched for the real clock (`Stopwatch`, `Task.Delay`, `WaitAsync`, `UtcNow`, `TimeProvider.System`) and for process-wide state (environment variables, static fields, the current directory, fixed file paths).

- **Real clock.** These classes wait on real time, poll to a real deadline, or assert on elapsed time:
  - `operations-postgresql`: `JobRecoveryPostgreSqlTests`, `JobLifecyclePostgreSqlTests`, `SchedulerEnlistmentPostgreSqlTests`, `SchedulerRecoveryPostgreSqlTests`, `JobLockHoldPostgreSqlTests`, `SchedulerCronPostgreSqlTests`, `SchedulerRolesPostgreSqlTests`, `WorkerProcessTests`, `OperationsWorkerStartPostgreSqlTests` (a 3-second wait, then nothing may have happened);
  - `catalog-operations-postgresql`: `CatalogJobsRunSchedulePostgreSqlTests`, `CatalogWriteLockPostgreSqlTests`, `CatalogPricingRefreshPostgreSqlTests` and `CatalogConsolePostgreSqlTests` (deadline polling);
  - `accounts-postgresql`: `AccountPasswordSettingsPostgreSqlTests`, `AccountExternalSignInPostgreSqlTests` (a cookie expiry checked against the real clock), and `AccountSessionPostgreSqlTests` and `AccountAccessPostgreSqlTests` (deadline polling);
  - `persistence-postgresql`: `PersistencePostgreSqlTests` (a cancellation after 300 ms must take at least 100 ms) and `TargetWebReadinessPostgreSqlTests` (deadline polling).

  The ones added by the implementation review only fail if work finishes too fast or never finishes, so load makes them more likely to pass.
- **Process-wide state.** Environment variables appear only in `CrossRuntimeRejectionPostgreSqlTests` and `ProviderClientsPostgreSqlTests`, under GUID-unique names. Temporary files are GUID-named, and the static fields are read-only. No class changes the current directory.

None of these needed a change. One rare collision is now possible: `WorkerProcessTests` releases a free port, starts the worker, and later asserts that nothing listens on that port, while other collections may bind port 0 or Docker may publish a container port in the meantime. The operating system picks from about 16,000 ports, so this is accepted, not fixed: a fix would edit test code, which this slice's window does not cover. No run flaked, so every real-clock class stayed in its feature collection, and no `realtime-postgresql` collection was added.

**Runs (task 3.3).** The branch was rebased onto `e9ca215` first. That commit added 321 pure analytics and deck tests with no collection; they were counted alone before the runs (321 passed). The baseline integration total is therefore 2,334 + 321 = 2,655. Each run was `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --no-build` with the xUnit report, after an incremental Release build.

| Run | Wall | Assembly time | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 4m18s | 256s | 2,655 | 2,652 | 0 | 3 |
| 2 | 4m21s | 260s | 2,655 | 2,652 | 0 | 3 |
| 3 | 4m30s | 269s | 2,655 | 2,652 | 0 | 3 |

In every run, the three skips were the baseline's three Phoenix comparison tests. The assembly time fell from 1,001s to 256–269s.

The PostgreSQL collections, now running at once:

| Collection | Tests | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- | --- |
| `operations-postgresql` | 74 | 251s | 246s | 257s |
| `accounts-postgresql` | 214 | 231s | 223s | 243s |
| `catalog-operations-postgresql` | 140 | 162s | 152s | 180s |
| `collection-domain-postgresql` | 84 | 110s | 106s | 113s |
| `persistence-postgresql` | 111 | 96s | 104s | 118s |
| `accounts-provider-postgresql` | 67 | 96s | 93s | 95s |
| `catalog-shape-postgresql` | 66 | 60s | 66s | 67s |
| `collection-shape-postgresql` | 40 | 41s | 39s | 45s |
| `catalog-read-postgresql` | 85 | 22s | 27s | 24s |

The four split collections hold 466 tests, the same as the old `persistence-postgresql`. Each collection runs slower than it did alone, because ten containers and their servers share the Docker VM's CPUs. `operations-postgresql` sets the floor now, so the `dotnet` lane takes about 4.5 minutes, and the `frontend` lane's Playwright run (about 6 minutes) becomes the gate's longest lane. Slice 3 targets it.

### Slice 3 Audit: Shared Browser-Test State (2026-11-23, task 4.1)

All 15 spec files were read for state that two workers, or the two projects, could share.

| Hazard | Where | Fix |
| --- | --- | --- |
| A known address's mailed link: a second sign-in between the count and the read takes the wrong link | `signInAsKnownUser` (the administrator on `accounts`; the two collection fixture users on `available`) | A lock per server and address around the count, the request, and the read |
| The seed-refresh and pricing-refresh jobs are one live job per server | the first three tests in `admin.e2e.ts`; the matrix rows "cancel confirmation open", "retry confirmation open", and "job ineligible" | The `admin-jobs` lock for the whole test |
| The per-address access-request limit (10 a minute) and the per-email mail cap (3 per 15 minutes) | every server but `rate-limited`: four workers sign in from 127.0.0.1, and each worker signs each known address in once per project | Both raised to 1000 |
| The `rate-limited` server's low limit (2 a minute) | `rate-limit.e2e.ts` only, once per project | None: the test already expects the other project to have spent part of the limit, and stops at the first `429` |
| Order inside a file | every file | `fullyParallel` stays `false`, so one file's tests still run in order on one worker. Only `accessibility-matrix.e2e.ts` runs in parallel mode; its rows share no variables and set up in a per-test `beforeEach` |
| The mail preview keeps the last 500 messages per server, and a known-address sign-in counts that address's messages | `accounts` and `available` | None: the suite has 42 mail-sending call sites, and the extra sign-ins from more workers add fewer than 20 messages a server, well under 500 |
| Stored sessions and fresh users | every file | None: stored sessions are cached per worker, and fresh users use `uniqueEmail`, which is random per call |
| The email-change limit (3 per user per 15 minutes) and the password-failure limit (per address and email) | `settings.e2e.ts`, `accounts.e2e.ts` | None: each test uses its own `uniqueEmail` user |

The other per-client limits keep their defaults, as Decision 5's table records.

### Slice 3: Browser Suite on Workers (2026-11-23, task 4.4)

Each run was `pnpm --filter @grimoire/frontend run e2e` against one release staged by `release:prepare`, at `f62009c` plus the slice 3 diff, with `retries: 0`. The orchestrator's `pnpm target:validate` shared the machine during part of runs 2 and 3.

| Run | Workers | Wall | Setup until the first test | Passed | Skipped | Failed |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 4 | 1m51s | 8s | 547 | 1 | 0 |
| 2 | 4 | 1m57s | 7s | 547 | 1 | 0 |
| 3 | 4 | 2m05s | 7s | 547 | 1 | 0 |
| `CI=1` | 2 | 3m16s | 8s | 547 | 1 | 0 |

The baseline took 6m06s on one worker with the same totals. These four runs predate the review fixes to `withLock` and the stack helpers. The final code passed two more full Playwright runs, as the `frontend` lane of the two combined-load attempts below (155s and 157s), with the same totals. The setup column runs from the command's start to the first finished test. It covers the container, the cluster SQL, and the seven servers, which now migrate, load fixtures, and start at once.

### Combined Load Blocked by Port Exhaustion (2026-11-23, task 4.5)

Two combined-load attempts failed in the `dotnet` lane, and neither failure involved the slice 3 files. The prefix, the `frontend` lane (Playwright on four workers, 155s and 157s), and the image build passed in both. In the `dotnet` lane, hundreds of PostgreSQL tests failed with `SocketException: Can't assign requested address`: the Mac had run out of ephemeral ports.

- **The budget:** macOS assigns outgoing connections local ports 49152–65535, which is 16,384 ports. A closed connection holds its port in TIME_WAIT for 30 seconds (`net.inet.tcp.msl` is 15,000 ms).
- **The cause:** `PostgreSqlFixture.BuildConnectionString` sets `Pooling = false` on every connection string it hands out, including those the application under test uses. So every database call opens a new TCP connection.
- **The measurement:** the integration tests alone, at the default thread count, peaked at 13,107 sockets in TIME_WAIT, sampled once a second. That run passed: 2,655 tests, 0 failed, 3 skipped, 262s. The 9 parallel PostgreSQL collections leave about 20% headroom, and in both failed attempts another session's PostgreSQL tests used it up.

The owner chose to fix the churn rather than cap test parallelism: slice 4 pools the test connections. Task 4.5 runs after slice 4.

### Slice 4: Pooled Test Connections (2026-11-23, task 5.3)

Each run ran the integration tests alone with `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --no-build` on main `271f32a`, after the Phoenix removal. Once a second, a sampler recorded the host's TIME_WAIT count and the highest client-backend count in any test container.

| Run | Wall | Tests | Failed | Skipped | Peak TIME_WAIT | Peak client backends |
| --- | --- | --- | --- | --- | --- | --- |
| Unpooled, on the slice's base | 269s | 2,655 | 0 | 3 | 11,591 | 50 |
| Pooled, first attempt | 226s | 2,655 | 4 | 3 | 1,486 | 9 |
| Pooled 1 | 231s | 2,655 | 0 | 3 | 1,338 | 52 |
| Pooled 2 | 226s | 2,655 | 0 | 3 | 1,500 | 25 |
| Pooled 3 | 219s | 2,655 | 0 | 3 | 1,527 | 9 |

- **Ports:** pooling cuts the peak TIME_WAIT by about 87%, from 11,591 (88% against the 13,107 slice 3 measurement) to at most 1,527 of the 16,384 ephemeral ports. No run hit `Can't assign requested address`. No thread cap is needed.
- **Server connections:** the client-backend peak stays well under each container's 100-connection limit. The brief peaks of 52 and 25 match the unpooled run's 50, which could hold no idle pooled session, so they most likely come from tests that open many connections at once; most samples read 7 to 9.
- **Totals:** every pooled run has the baseline totals, and the three skipped tests are the same in every run.
- **Time:** the suite is 14–19% faster: 219–231s against 269s.
- **The one further test:** the first pooled attempt failed the four cases of `UpdateRacingAReplacementThatDeadlocksEndsInOneSerialOrder`. A pooled web-role session kept the `deadlock_timeout` it started with (`1s`) instead of the test's `ALTER ROLE … SET` value. The test now clears the fixture's pools after the change; Decision 9 records why. The four cases then passed on their own, and in all three full runs.

### Combined Load After Pooling (2026-11-23, task 4.5)

Each run ran the serial prefix, then the `dotnet` lane, the `frontend` lane, and `docker build --file Dockerfile.target --tag grimoire-target:accel-measure .` at once, on main `89dc61f` (slice 4), with nothing else running PostgreSQL tests. A sampler under `/bin/bash` recorded the host's TIME_WAIT count once a second.

**First three runs.** The `dotnet` lane passed in all three: 3,087 passed, 0 failed, 3 skipped, and no port errors. Lanes took 267–313s; runs took 294–347s. Run 1's `frontend` lane failed one test, `accounts.e2e.ts` "signs in with the keyboard alone…". It read the URL once, as soon as "Sign Out" appeared, and the router had not yet left `/users/log-in/confirm`. The check now retries with `toHaveURL`. Runs 2 and 3 passed it. These runs recorded no TIME_WAIT samples: Homebrew `bash`, which the runner used, gets empty output from `netstat`, while `/bin/bash` does not. The slice 4 samples above came from a script under `/bin/bash`, so they stand.

**Three runs after the fix:**

| Run | Prefix | `dotnet` lane | `frontend` lane | Image | Lanes wall | Total | .NET passed / failed / skipped | Playwright passed / skipped | Peak TIME_WAIT |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 28s | 291s | 156s | 1s | 291s | 319s | 3,087 / 0 / 3 | 547 / 1 | 1,637 |
| 2 | 29s | 294s | 151s | 1s | 294s | 323s | 3,087 / 0 / 3 | 547 / 1 | 1,601 |
| 3 | 31s | 325s | 174s | 1s | 325s | 356s | 3,087 / 0 / 3 | 547 / 1 | 1,704 |

- **Totals:** the .NET totals match the orchestrator's whole-gate run on main after the Phoenix removal (3,087 tests), and Playwright matches the baseline (547 passed, 1 skipped). No run had a new skip or a port error.
- **Ports:** the peak TIME_WAIT under the full combined load is at most 1,704 of 16,384.
- **Opt-in timing (slice 4 review, minor 1):** no `DatabaseBusy` refusal appeared in six combined runs, so no wait was added.
- **Worker count:** Playwright stays on four local workers. Beside the .NET lane it took 151–174s, well inside the `dotnet` lane, which sets the gate's length.
- **Image build:** BuildKit's cache held every layer (1–2s), because no file the image copies had changed since its last build. A cold image build was not measured here; the whole-gate run in task 6.1 includes whatever the cache holds then.
- **Prefix:** 28–31s here, with the build already current.

### Whole Gate (2026-11-23, task 6.1)

The orchestrator ran `pnpm target:validate` once, on the tree of main `16c7a55`, which contains every slice of this change (through `89dc61f` and `4da08f7`). Nothing else used the target Compose project during the run. This change accepts that run as task 6.1's evidence: it is the same command on the final code. The task's condition of the Repository Owner's go-ahead applied to this session starting the shared stack; this session did not run it, and the orchestrator ran its own gate on main. The per-lane JSON, logs, and xUnit reports are preserved outside the repository with the orchestrator's evidence for `16c7a55`. The prefix times and the 4m59s total come from the gate's console summary, which the orchestrator relayed; the lane and step times below were recomputed from the lane JSON.

**Result:** passed in 4m59s of wall-clock time.

| Step or lane | Whole gate | Baseline (serial) |
| --- | --- | --- |
| tool restore | 0s | not timed |
| `dotnet format --verify-no-changes` | 14s | 12s |
| `dotnet build -c Release` (incremental) | 0s | 4s |
| `frontend:check` | 14s | 15s |
| `release:prepare` | 1s | in `frontend:e2e` |
| **`dotnet` lane** | **4m29s** | |
| `dotnet test --solution … --no-build` | 4m26s | 16m43s |
| four EF pending-model checks | about 3s | 3s |
| **`frontend` lane:** Playwright | **2m28s** | 6m06s |
| **`stack` lane** | **1m59s** | |
| `test:target-scripts` | 4s | 3s |
| image build | 29s | 11s (warm cache) |
| Compose: clean volume, start, verify, restart gates, stop | 1m25s | not run |
| **Total** | **4m59s, Compose included** | **about 23m40s, Compose excluded** |

- **Totals:** `Grimoire.Server.IntegrationTests` 2,568 tests, 2,565 passed, 0 failed, 3 skipped, the same three skips as every earlier run. `Grimoire.Server.Tests` 383 passed. The new `Grimoire.GameRules.Tests` 225 tests, 212 passed, 13 skipped. Playwright 547 passed, 1 skipped, with no retries or flaky tests.
- **Counts differ from the earlier runs** because main gained other changes between them. `7b33ef2` (the rules capability layer and turn structure) added 13 skipped engine tests to `Grimoire.GameRules.Tests`, which already existed at the combined-load runs. `16c7a55` (the database model) deleted the legacy-identity integration tests, 87 fewer. No test that ran in this change's earlier evidence is newly skipped.
- **Speed:** the gate takes about 5 minutes instead of about 24 without Compose, a cut of about 79%. The `dotnet` lane sets its length; Playwright and the `stack` lane finish inside it.
- **A race pooling exposed:** `16c7a55` also fixed a test-only race in `JobLifecyclePostgreSqlTests` cases 10 and 17. The retry trigger was due at once and could fire before the test read it; faster pooled connections made that window reachable. That fix drops an `Assert.NotEmpty` on a due-now trigger and lets the job's completion prove the run instead. It is that commit's assertion change, not this change's.
- **Deferred:** `TEST_PROJECTS` in `scripts/target/stack.mjs` (and its pin in `stack.test.mjs`) does not list `Grimoire.GameRules.Tests`, which landed after slice 1. The report still prints that assembly, but a missing report from it would not be named (Decision 1). The fix is two lines in a shared file this change no longer holds, so it goes to the orchestrator.

### CI (2026-11-23, task 6.2)

CI was not run. Nothing in this program is pushed, and the remote has had no runs since 2026-03-26. Acceptance rests on local evidence: the baseline (task 1.3), the concurrent lanes (2.4), the parallel collections (3.3), the browser suite on workers (4.4), the combined load (4.5), pooled connections (5.3), and the whole gate (6.1). The two-worker Playwright setting for `CI` ran once locally with `CI=1` (task 4.4).
