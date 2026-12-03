TL;DR: `pnpm validate` took 9m36s on a quiet machine on 2026-12-03. The .NET lane set that length at 8m51s, and for its last three and a half minutes the machine was mostly idle while one to three long xUnit collections finished, because xUnit v3 starts collections in random order. This change first makes the gate remember its timings (a local JSONL history, a `pnpm validate:history` report, and a one-line warning on regressions). It then starts the longest collections first, splits the longest one, and trims the gate's scheduling. Cloning a migrated template database and cheaper per-test web hosts are the next big levers; the measurements are recorded here and the work is deferred.

## Context

- **The gate today.** `validate()` in `scripts/stack/stack.mjs` runs a serial prefix (tool restore, `dotnet format`, the Release build, `frontend:check`, `release:prepare`), then three lanes as child processes: `dotnet` (`dotnet test --solution` with the xUnit report, then four EF pending-model checks), `frontend` (Playwright on four workers), and `stack` (`test:scripts`, the image build, and the clean-volume Compose start, verify, restart gates, and stop). It prints per-step times, a lane summary, and the ten slowest xUnit collections, and keeps none of it. A validate-profile lock in the Git common directory lets one run at a time act on the `grimoire-validate` stack, across worktrees.
- **Growth since the first iteration.** On 2026-11-23 the gate took 4m59s with 2,568 integration tests, 383 server tests, 225 rules tests, and 547 Playwright tests. On 2026-12-03 `main` has 4,684 integration tests, 442 server tests, 1,641 rules tests, and 842 Playwright tests. The integration tests now have 30 fixture collections with a PostgreSQL container each, against 9 then.
- **xUnit facts (xunit.v3 3.2.2).** `DefaultTestCollectionOrderer` orders collections "in an unpredictable and unstable order". The default `conservative` algorithm runs at most `maxParallelThreads` tests at once, the processor count (14 here), and a collection runs its tests one at a time, so at most 14 collections run at once. An assembly-level `[assembly: TestCollectionOrderer(typeof(T))]` replaces the order; `ITestCollection.TestCollectionDisplayName` names each collection.
- **The machine.** 14 CPUs; Docker Desktop's VM has 10 CPUs and 16 GB. Other projects and other worktrees' gates share it, which is why recent runs ranged from 9m41s to 19m14s.

## Measured Baseline

All runs used `main` at `2483198a`, in this worktree, holding the validate-profile lock, started when the 1-minute load average had fallen below 3 (4-minute cap). The machine was otherwise as the owner uses it.

### The Whole Gate (2026-12-03 13:17 UTC; load 2.99, 8.16, 15.36 at start)

| Step or lane | Time |
| --- | --- |
| tool restore | 0s |
| `dotnet format --verify-no-changes` | 25s |
| Release build (incremental) | 0s |
| `frontend:check` | 18s |
| `release:prepare` | 1s |
| **Prefix** | **44s** |
| **`dotnet` lane** | **8m51s** |
| `dotnet test --solution` | 8m48s |
| four EF pending-model checks | 4s |
| **`frontend` lane:** Playwright, 4 workers | **4m34s** |
| **`stack` lane** | **2m48s** |
| `test:scripts` | 1m10s |
| image build | 8s |
| Compose: clean volume, start, verify, restart gates, stop | 1m29s |
| **Total** | **9m36s** |

Totals: integration 4,684 tests (4,678 passed, 6 not run as explicit), rules 1,641 (1,636 passed, 5 not run), server 442 passed, Playwright 841 passed and 1 skipped. The process tree used 3,036 CPU-seconds of user time and 342 of system time, not counting Docker's VM.

### Where The .NET Lane Goes

A sampler read each process group's CPU every 5 seconds. For about the first five minutes, the integration tests (300–650%), Docker's VM (250–500%), the rules tests (up to 330%), Chromium, and Node together kept the 14 CPUs nearly saturated, with load at 30. After that, the integration process ran at about 200% and the VM at about 150%. From 330 seconds into the assembly to its end at 527 seconds, only three collections, then one, were running:

| Collection | Started | Ended | Tests |
| --- | --- | --- | --- |
| `accounts-postgresql` | 69s | 527s | 216 |
| `operations-postgresql` | 293s | 505s | 75 |
| `DeckTransportContractTests` | 290s | 484s | 180 |

`accounts-postgresql` took 458 seconds. Its classes: `AccountExternalSignInPostgreSqlTests` 222s (89 tests), `AccountPasswordSettingsPostgreSqlTests` 127s (25 tests, with real 250 ms to 7 s delays), `AccountSessionPostgreSqlTests` 64s, and the rest 45s.

### The Integration Tests Alone (13:27 UTC; load 5.20 at start)

The integration tests ran alone with measurement-only timers, never committed, around the fixture's reset and `migrate`, the web host's creation and disposal, and the test OIDC issuer's start. The assembly took 409s, and its collections' times summed to 3,790s.

| Work | Calls | Total | Each |
| --- | --- | --- | --- |
| `migrate` (`PostgreSqlFixture.MigrateAsync`) | 1,145 | 905s | 0.79s |
| web host creation (`GrimoireWebApplicationFactory.CreateHost`) | 1,264 | 987s | 0.78s |
| fixture reset (drop and recreate roles and database) | 1,327 | 68s | 0.05s |
| web host disposal | 1,272 | 4s | — |
| test OIDC issuer start | 102 | 0.4s | — |

`migrate` and host creation together are half of all integration test time. `migrate` provisions an RSA-3072 signing key every time; that alone measured 107–588 ms, median 229 ms, under load.

The run also hit a new flake: `PostgreSqlFixture.InitializeAsync` failed for the `DeckReportServiceTests` collection with `Received unknown response H for SSLRequest`, so that collection's 16 tests failed. The fixture's connection reached an HTTP server instead of PostgreSQL (Decision 8).

### More Threads Do Not Help

Two more integration-only runs, without the timers, tested whether the assembly is short of threads:

| Run (UTC) | Setting | Load at start | Assembly | Failures |
| --- | --- | --- | --- | --- |
| 13:53 | `DOTNET_ThreadPool_ForceMinWorkerThreads=0x80` | 4.43 | 7m06s | 65: the fixture flake, deck-import collection |
| 14:04 | `--max-threads 2x` (28 collections at once) | 4.41 | 7m04s | 1: `JobRecoveryPostgreSqlTests.Case19…`, `worker-a did not check in` after 1m36s |

Neither beat the 13:27 run's 6m49s. The machine, not the thread count, limits the assembly, so this change keeps the default `maxParallelThreads` and changes the order instead.

### One Class Alone, And Contention

`AccountExternalSignInPostgreSqlTests` alone took 89s for 89 tests: `migrate` 0.53s and host creation 0.16s each. It took 200s in the integration-only run and 222–371s inside gates. Contention, not the tests' own work, makes the long collections long. That is why the order in which collections start matters as much as their length.

### Scheduling Simulation

Replaying measured collection times on 14 slots. The in-gate column uses the whole-gate run's report (collections summed to 5,252s, and the assembly actually took 527s); the integration-only column uses the 13:27 run.

| Order | In the gate | Integration only |
| --- | --- | --- |
| Random (today): median of 200 shuffles | 574s (90th percentile 696s) | 443s (90th percentile 523s) |
| Longest first | 458s, set by `accounts-postgresql` | 365s |
| Longest first, with `AccountExternalSignInPostgreSqlTests` in its own collection | 375s; the sum divided by 14 is also 375s | 271s, set by `DeckTransportContractTests`; also the sum over 14 |

In the gate, the split and the order together would take the assembly from 527s to about 375s, about 150 seconds. The simulation assumes each collection keeps its measured length when it moves; slice B's evidence measures the real effect.

### Playwright Alone (13:35 UTC)

| Workers | Wall | Result |
| --- | --- | --- |
| 4 | 194s | 841 passed, 1 skipped |
| 6 | 149s | 841 passed, 1 skipped |

Inside the gate, the same suite took 4m34s on four workers, because the .NET lane loads the machine.

### Loaded Runs For Comparison

From the lane results other worktrees left behind (`.tmp/validate/*.json`; prefix times were printed only):

| Run | `dotnet` lane | `frontend` lane | `stack` lane | `accounts-postgresql` |
| --- | --- | --- | --- | --- |
| main checkout, 2026-12-02 12:43 | 11m32s | 5m35s | 3m30s | 556s |
| `adopt-independent-change-conventions-d`, 2026-12-02 17:19 | 21m59s | — | 3m53s | — |
| `add-mechanic-glossary-1`, 2026-12-02 23:59 | 8m38s | 4m49s | 2m44s | 505s |

`accounts-postgresql` was the slowest collection in every run that kept its report.

### Recent Flakes

| Flake | Where | Seen | Diagnosis |
| --- | --- | --- | --- |
| Fixture connects to an HTTP server: `Received unknown response H for SSLRequest` | `PostgreSqlFixture.InitializeAsync` | both of this proposal's integration-only runs (13:27: `DeckReportServiceTests`, 16 tests; 13:53: the deck-import collection's three classes, 65 tests); not in the whole-gate run | Harness: a port collision between Docker Desktop's published port and a test HTTP server (Decision 8) |
| `accessibility-matrix.e2e.ts:904` teardown timeout | the administrator rows, some under the `admin-jobs` lock | recent gates, per the orchestrator | Harness until shown otherwise; needs the failing log (Decision 8) |
| `JobRecoveryPostgreSqlTests.Case19…` and `Case20…` worker check-in timeout | `operations-postgresql` | recent gates; Case19 again in this proposal's `--max-threads 2x` run | Real-clock waits under load (Decision 8) |
| `JobLifecyclePostgreSqlTests.Case17RetryReplacesThePendingBackoffTriggerAndRunsOnce` (`executing`, expected `available`) | `operations-postgresql` | once, `index-rules-tests-by-number` | Real-clock race; passed 3 of 3 alone |
| `decks-journeys.e2e.ts:228` | Playwright | once, `close-commander-playtest-gaps` | Under load only; passed 12 of 12 alone |
| Frontend unit-test timeouts under load | Vitest | before the first iteration moved `frontend:check` into the prefix | Mitigated; none seen since |
| `analytics-*.e2e.ts` across UTC midnight | Playwright | 2026-12-02 | Fixed in its own session (`fix-analytics-e2e-tests`); not this change's |
| `WebReadinessPostgreSqlTests.RefusalFoundAfterStartupExitsTheWebProcessNonZero` | `persistence-postgresql` | 2026-11 and 2026-12-01 | Fixed by `2d0bee43`, which is on `main` |

## Goals / Non-Goals

**Goals:**

- Every run leaves a timing record. Anyone can see a slowdown from a command, without a measuring pass, and the gate itself says when a run was slow.
- Cut the gate's quiet-machine wall time from 9m36s to about 7 minutes (acceptance gate: at most 7m30s), with no loss of coverage.
- Remove the flakes whose cause is the harness.

**Non-Goals:**

- Changing production code, a test's assertions, the set of tests, or skips.
- Cloning a template database or reworking per-test web hosts (Decision 11 records why and what was measured).
- CI's job layout, the Compose topology, and its durable database.
- New dependencies.

## Decisions

### 1. The run history

Every `pnpm validate` that starts its first step appends one JSON line to the history file, whether it passes, fails, or is interrupted by SIGINT or SIGTERM. A refusal before the first step (a running stack, a held lock) writes nothing, and neither does SIGKILL. The direct `validate-lane` command writes nothing.

- **Where.** `grimoire-validate-history.jsonl` in the directory `git rev-parse --git-common-dir` names, beside the default validate-profile lock. The path is computed from Git directly, not from the lock directory, which `GRIMOIRE_VALIDATE_LOCK_DIR` can move. Every worktree of the clone appends to the one file, so a trend spans the worktrees the gates actually run in, and the file is outside every working tree, so it is never committed. The owner suggested `.tmp/`; `.tmp/` is per worktree and `validate()` empties `.tmp/validate` on every run, so it would split the history into a file per short-lived worktree. `GRIMOIRE_VALIDATE_HISTORY` points it elsewhere. Every reader and writer function takes the path as an argument, so the script tests always pass a scratch path and never touch the default.
- **When.** In `validate()`'s `finally` block, after the summary, while the run still holds the lock, so two runs never append at once. `outcome` is `passed` only when a flag set as the `try` block's last statement is set. Writing is one `appendFileSync` of one line. Any failure to read reports or write the line prints one note and never changes the gate's exit code.
- **Interrupted runs.** While the gate runs, `validate()` handles SIGINT and SIGTERM: it synchronously appends a record with outcome `interrupted`, built from the prefix results so far and whatever lane JSON files exist, removes its handlers, and re-raises the signal with `process.kill(process.pid, signal)`. It does not release the lock and does not call `process.exit`, so the process ends as it does today: the `exit` hook that terminates lanes does not run, lanes that are still alive stay registered under the lock, and the existing stale-lock reclaim frees it once every registered process has ended. A `recorded` flag, checked by both this handler and the `finally` block, keeps a run to one record, and the `finally` block removes the handlers. A step or lane that ended by SIGINT or SIGTERM also makes the outcome `interrupted`, since Ctrl-C reaches the whole process group and a blocked `spawnSync` step can fail before the handler runs: `run()` puts the child's signal on the error it throws, `timedStep` and `runLane` store that `signal` in their result entries, and the `finally` block derives `interrupted` from them. A step or lane killed by SIGKILL stays `failed`.
- **Testable without a gate.** The handler lives in `validate-history.mjs` as `installInterruptRecorder({ historyFile, buildRecord })`, returning a function that removes it. `validate()` only calls it. The script test runs a small child Node process, never `validate()`, that takes a validate lock in a scratch `GRIMOIRE_VALIDATE_LOCK_DIR`, installs the recorder with a scratch history file, keeps its event loop alive with a timer, and signals itself. It passes `env: {}` to `acquireValidateLock`, so the live gate's `GRIMOIRE_VALIDATE_LOCK_TOKEN` can never make it re-enter the real lock; the test then checks one `interrupted` record, a signal exit, and a lock directory that still exists. Nothing in the test touches `.tmp/validate`, `.tmp/e2e`, Docker, or the default history, because `test:scripts` runs inside a live gate's `stack` lane.
- **Size.** When the file passes 1,000 lines, the writer writes the newest 500 to a temporary file in the same directory and renames it over the history, so a crash mid-trim never loses the file. A passing run's record is about 10 KB (60 collections at about 130 bytes, plus steps and Playwright's lists); a run with many failures can reach about 40 KB. The file stays near 10 MB, which the warning reads once per run.
- **Record, schema 1.**

  | Field | Content |
  | --- | --- |
  | `schema` | `1` |
  | `startedAt`, `finishedAt` | ISO 8601 UTC |
  | `commit`, `branch`, `dirty` | `git rev-parse HEAD`, the branch or `null` when detached, whether `git status --porcelain` printed anything |
  | `worktree` | the worktree directory's name, never its path |
  | `cpus` | `os.availableParallelism()` |
  | `load` | `start` and `end`: the 1-, 5-, and 15-minute load averages; `peak`: the highest 1-minute load sampled every 15 seconds during the run |
  | `normalLoad` | Decision 2's classification, decided at start |
  | `outcome`, `failedLanes` | `passed`, `failed`, or `interrupted`; the lanes that failed, with `prefix` when the prefix failed (then `lanes` is empty) |
  | `totalSeconds` | the gate's wall time |
  | `steps` | every step: lane (`prefix`, `dotnet`, `frontend`, `stack`), label, outcome, seconds |
  | `lanes` | each lane's outcome and seconds |
  | `dotnetTests` | each assembly's total, passed, failed, skipped, not-run, and seconds; the 40 slowest collections of the integration assembly and the 10 slowest of each other assembly, with name (Decision 6's key), test count, seconds, and start and end in seconds from the assembly's start (the earliest `start-rtf` and latest `finish-rtf` of its tests); the integration assembly's last three collections to finish; up to 20 failed tests per assembly, each with its name and the first line of its message, cut to 200 characters; `null` when no report was written |
  | `playwright` | expected, unexpected, flaky, and skipped counts; total retries; the 10 slowest spec files with summed seconds; the 10 slowest tests with project and seconds; up to 20 failed tests with file, line, title, and the first line of the error, cut to 200 characters; the titles of flaky and retried tests; `null` when no report was written |

  Step labels are those the summary already prints, so a record and a console log read alike. A record never holds a test's output beyond those first lines, an environment variable, or a path outside the repository: absolute paths in messages are cut to repository-relative form or removed.

- **Flaky tests.** With `retries: 0`, Playwright never reports a test as flaky or retried, and xUnit has no retries, so those fields stay empty until retries are turned on; they are kept so the record need not change then. The history finds flakes instead: `validate:history` lists a test as flaky when it failed in one record and passed in a later record of the same commit with a clean tree (`dirty: false`), and lists every test that failed in two or more of the last 20 records.

### 2. Normal load and the baseline

- **Normal load.** A run counts as started under normal load when its 1-minute load average at start is at most 0.35 times `cpus` (4.9 on this machine). Run 1 above started at 2.99. The gate's own work drives load to about 30, so load during a run says little about other activity; the start is the one reading that does. `load.peak` is kept for the reader. Two known gaps: a run started within about two minutes of the previous gate starts above 4.9 and never enters a baseline, and a heavy job that starts after the run begins goes unnoticed (the median of 10 absorbs the odd such run). `docs/development/development.md` says both.
- **Baseline.** For a lane, a step, the total, or a collection: the median of that value over the 10 most recent earlier passing records that started under normal load and have it. With fewer than 3 such records, there is no baseline and nothing is compared.
- **Regression.** A value is a regression when it is at least 1.25 times its baseline and at least 20 seconds longer (30 seconds for a collection). Steps with a baseline under 10 seconds are not compared.

The thresholds are constants in `validate-history.mjs`, named and tested. Run-to-run variation on a quiet machine is not yet known; the evidence runs in Decision 12 record it, and the plan revisits the 1.25 factor if a quiet rerun of unchanged code would trip it.

### 3. The warning in the summary

After the summary table and the .NET test report, `validate()` reads the history (before appending its own record) and prints at most six lines:

- under normal load, one line per regressed lane, step, or total, longest first, for example `slower than usual: lane dotnet 11m02s against a baseline of 6m55s over 10 runs (+59%)`, and one line when a slowest collection regressed;
- under heavy load, one line: `load was 11.2 on 14 CPUs at start; this run is not compared with the baseline`;
- with no baseline yet, nothing.

It never changes the exit code.

### 4. `pnpm validate:history`

`node scripts/stack/validate-history.mjs`, a small reader with no dependency. Pure functions (parse, classify, baseline, regressions, render) are exported and tested; the command only reads the file and prints.

- With no options it prints:
  - the 15 most recent runs, newest first, one line each: start time, worktree, short commit, outcome, load at start (marked when not normal), total, prefix, the three lanes, and the .NET and Playwright totals;
  - per lane, prefix step, and total: the baseline (Decision 2), then the last 8 normal-load passing values, oldest to newest, as the trend;
  - the latest normal-load run's 10 slowest collections and 5 slowest spec files, each against its baseline;
  - every regression in the latest run, and every passing run whose .NET or Playwright totals fell against the previous passing run on the same branch;
  - the flaky and repeatedly failing tests (Decision 1), with the runs they failed in.
- Options: `--limit <n>` for the run list, `--json` for the computed report, `--file <path>` for another history, and `--collection-weights` to print Decision 6's weight table from the baseline.
- A malformed line is skipped and counted in one closing line.

### 5. A Playwright JSON report

`playwright.config.ts` adds `['json', { outputFile: join(outputRoot, 'results.json') }]` beside the list and HTML reporters, so `.tmp/e2e/results.json` holds every test's project, file, status, duration, and retries. `validate()` deletes that file before the lanes start, so an earlier run's report is never read as this run's. The record reads `stats` and the suites tree; if the file is missing or unreadable, `playwright` is `null`.

### 6. Start the longest collections first

`tests/Grimoire.Server.IntegrationTests/Harness/LongestFirstCollectionOrderer.cs` implements `ITestCollectionOrderer`, and the assembly attribute in `Harness/AssemblyAttributes.cs` selects it. Its tests are in `Harness/LongestFirstCollectionOrdererTests.cs`. It orders by a weight in seconds from `CollectionWeights.cs` beside it, largest first. The key is the collection's display name with the per-class form `Test collection for <fully qualified class name> (id: <hash>)` cut to the fully qualified class name, the same rule `summarizeXunitReports` in `stack.mjs` applies, so a fixture collection's key is its name (`accounts-postgresql`) and a per-class collection's is, for example, `Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests`. The history records the same key, `--collection-weights` prints it, and both the script tests and the orderer's test cover the rule. A collection without a weight comes after every weighted one, in ordinal order of its display name, so the order is stable from run to run.

- **The weights** are seconds, rounded to 5, for the integration assembly's 25 slowest collections. `pnpm validate:history --collection-weights` prints them as the median over the baseline runs (Decision 2); with fewer than 3 baseline runs it prints the latest passing record's times and says so in a header line. The first table cannot come from the history, since slice A leaves only two records: slice B seeds it from this proposal's measured reports (the whole-gate run and the integration-only runs), re-measured after merging `main`, and seeds the split as about 220 for `accounts-external-postgresql` and about 235 for what stays in `accounts-postgresql`. Without a seed the new collection would start last and become the tail. A stale weight only costs time; it never changes which tests run or what they assert. The validate summary's slowest-collection list shows when the table has drifted.
- **What the orderer controls.** xUnit queues each collection in the orderer's order, and each waits for one of the `maxParallelThreads` slots, so the start order follows the table only roughly. Slice B's evidence records the actual start order from the record's start offsets. No collection in the repository sets `DisableParallelization`; one that did would run after every parallel collection whatever the order.
- **Why a table, not a rule.** The orderer receives only collections, not their test counts, and a collection's length depends on its tests' setup, not on how many there are. `DeckTransportContractTests` has no fixture yet runs for three to four minutes.
- **Real-clock collections.** Starting `operations-postgresql` first puts its real-clock tests in the most loaded minutes. The evidence runs in Decision 12 watch for its known flakes. If they fail more often, its weight drops so it starts after the CPU peak, and the evidence records that.
- **The rules and server test assemblies** keep the default order. Both finish well inside the integration assembly.
- **CI** gets the same order, since it runs the same assembly.

### 7. A collection for the external sign-in tests

`AccountExternalSignInPostgreSqlTests` moves from `accounts-postgresql` to a new collection, `accounts-external-postgresql`. The new collection is defined in `tests/Grimoire.Server.IntegrationTests/Accounts/AccountsExternalPostgreSqlTestGroup.cs`, an `ICollectionFixture<PostgreSqlFixture>` with its own container, as the first iteration's split did. Only the class's `[Collection]` attribute changes. The class shares no static state with the rest of `accounts-postgresql`: it starts its own OIDC issuers on port 0, and its time provider and mailer are per instance.

That leaves the two parts at 89s and about 130s alone, and 200s and 165s in the integration-only run. The simulation puts the assembly at 271s, where it meets the sum-over-14 floor, so further splits would not pay until the total work falls.

### 8. Flakes

- **The fixture that reached an HTTP server.** This one comes first, in slice B, because it failed a collection in both integration-only runs and slices B and C each need three runs with zero failures. Docker Desktop publishes a container's port on the wildcard address, and it picks that port inside its VM without seeing the Mac's listeners. On macOS a socket with `SO_REUSEADDR`, which .NET sets on Unix, may bind `127.0.0.1:p` while a wildcard listener holds `p`, and loopback connections then reach the more specific socket. That can happen in either order: a test server bound to `127.0.0.1:0` is handed a port Docker already publishes, or Docker publishes a port that an HTTP listener on `127.0.0.1` already holds (another worktree's dev server, or this suite's child web processes, such as `Operations/WorkerProcessTests.cs`, which picks a port, frees it, and hands it to a child).
  - **Reproduce both orders** with a small bind loop, and record which reproduces.
  - **Guard the fixture, whatever the repro shows.** `PostgreSqlFixture` builds its container from a builder method into a replaceable field instead of the `readonly` inline one. After the container starts, it opens one Npgsql connection with a 5-second timeout. On any exception from the start or that probe, it disposes the container and builds and starts a new one, up to three attempts, then fails with the last error. Each retry writes one line to standard error, which lands in the `dotnet` lane's log, naming the collection, the attempt, and the error's first line. This changes only how the fixture reaches its disposable database. The probe catches a misroute present at start, which is the reverse order; a misroute that begins mid-collection is covered only by the loopback bind below.
  - **Bind to loopback only if the forward order reproduces.** Testcontainers 4.16.0's `WithPortBinding` overloads take no host address, so the fixture would set `HostConfig.PortBindings["5432/tcp"]` with `HostIP = "127.0.0.1"` through `WithCreateParameterModifier`. In the reverse order that would only turn a misroute into a "port not available" start failure, which the guard's retry handles.
- **`accessibility-matrix.e2e.ts:904`.** Get the failing run's log from the orchestrator or, once slice A has landed, from the history's failed-test entries. If the timeout is the `admin-jobs` lock wait or a server restart in teardown, the fix is in the lock helper or teardown, which is harness. If the cause is in the page under test, hand it to the change that owns that page.
- **`JobRecoveryPostgreSqlTests` cases 19 and 20, and `JobLifecyclePostgreSqlTests` case 17.** They wait on real time inside the test. This change edits no test body, wait budget included. It records each failure's message and the gate's load from the history, and it may lower `operations-postgresql`'s weight (Decision 6) so these tests start after the CPU peak. A fix inside the tests goes to the Operations feature's next change, with the diagnosis.
- **`decks-journeys.e2e.ts:228`.** The same rule applies: diagnosis here; any change to the spec's own waits goes to the Decks feature's next change.

A harness fix here touches only fixtures, locks, ports, teardown helpers, scheduling, and configuration. It never touches a test's body or assertions, and a flake that needs one is recorded and handed off.

### 9. Ranked options and expected savings

Savings are on the quiet-machine gate of 9m36s. The `dotnet` lane sets the gate's length until it falls below the `frontend` lane.

| Rank | Option | Expected saving | Risk | In this change |
| --- | --- | --- | --- | --- |
| 1 | Timing history, report, and warning (Decisions 1–5) | None directly; it keeps the next creep visible and measures everything below | Low: a local file and a reader | Yes, slice A, first |
| 2 | Longest-first order plus the external sign-in split (Decisions 6 and 7) | About 150s off the `dotnet` lane in the gate (527s to about 375s, Scheduling Simulation), taking the gate to about 7m05s; the evidence in Decision 12 replaces this estimate | Low: scheduling only; real-clock tests start in the busiest minutes | Yes, slice B |
| 3 | Move the EF checks to the `stack` lane | 4s off the critical path | Low | Yes, slice C |
| 4 | Run `dotnet format` beside `frontend:check` in the prefix | About 18s | Low: neither reads the other's output | Yes, slice C |
| 5 | Playwright on 6 workers | 45s alone (194s to 149s); in the gate only if the `frontend` lane sets the length | Medium: more load during the CPU peak | Yes, slice C, only if Decision 12's runs show the gain and no flake |
| 6 | Fix the harness flakes (Decision 8) | A rerun avoided is about 10 minutes | Low | Yes: the fixture flake in slice B, the rest in slice D |
| 7 | Clone a migrated template database instead of `migrate` per test | `migrate` is 905 of 3,790 collection-seconds (24%); a clone would save up to about 0.6s of each 0.79s call, about 700 collection-seconds (18%) | High: needs proof that a clone equals a fresh `migrate` (schema, grants, marker, credentials) and stable roles across resets | No: deferred (Decision 11) |
| 8 | Cheaper per-test web hosts | Host creation is 987 of 3,790 collection-seconds; 0.16s alone against 0.78s in the suite, so contention, not the host's own work, dominates | Medium: needs profiling first | No: deferred (Decision 11) |
| 9 | Shorten `ReadinessAnswersWithinTheCapForAnUnroutableCatalogHost` (123s, mostly waiting for an unroutable connection's 60-second timeout) | Nothing until the assembly falls near 2 minutes | Low, but it edits a test's input | No: deferred |
| 10 | Speed up `test:scripts` (70s, three `staple-coverage` tests at about 22s each) | Nothing: the `stack` lane is not on the critical path | Low | No |

### 10. Write sets and coordination

- **Owned:** `scripts/stack/validate-history.mjs`, `scripts/stack/validate-history.test.mjs`, `tests/Grimoire.Server.IntegrationTests/Harness/**`, `tests/Grimoire.Server.IntegrationTests/Accounts/AccountsExternalPostgreSqlTestGroup.cs`, and `tests/Grimoire.Server.IntegrationTests/Accounts/AccountExternalSignInPostgreSqlTests.cs`.
- **Shared:** `scripts/stack/stack.mjs`, `package.json`, `src/frontend/playwright.config.ts`, and `docs/development/development.md`.
- **Shared for slice B:** `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, for Decision 8's guard. `add-mechanic-glossary` shared `Persistence/**` on this branch's base; `main` has since archived it (`135a1542`), so the file is contested only if another building change shares it when slice B is claimed.
- **Added in slice D:** only the harness files a confirmed cause names, such as the `admin-jobs` lock or teardown helper under `src/frontend/e2e/support/` for `accessibility-matrix.e2e.ts:904`. No test file is added: slice D edits no test body.
- **Re-measure after merging `main`.** `main` has added collections and tests since `2483198a`. Slice B takes the base totals and the seed weights from a gate run on the merged base.
- **`scripts/stack/stack.test.mjs`.** `adopt-independent-change-conventions` owns it while its slice D builds, and shares `stack.mjs` and `package.json`. Slices A and C edit `stack.test.mjs` (its source-shape tests pin `validatePrefix()`, the lanes, and the summary), so they start only after that change narrows `owned` to drop `stack.test.mjs`; then this change shares it. The `test:scripts` list: if adopt's task 5.4 (`node --test "scripts/*/**/*.test.mjs"`) has landed, `validate-history.test.mjs` is picked up by the pattern; if not, slice A adds it to the list in `package.json`.
- **No overlap in requirements.** `adopt-independent-change-conventions` adds "Feature-Owned Stack Verification Checks" and `add-mechanic-glossary` modifies "Playtest Diagnostics" in `delivery-and-operability`; this change modifies only "Compact Validation Gate".
- **Slices** run in order A, B, C, D on `change/track-and-shorten-validation/<a…d>` branches, each merged before the next, because A's history measures B and C. Slice B touches no file A or C touches, so it may build beside A if the owner wants it sooner; its evidence then runs after A merges. Task 1.4 says how the first claim changes then.

### 11. Deferred levers

- **Template clone.** About a third of `migrate`'s 0.79s average is contention; alone it is 0.53s, and RSA-3072 key generation (median 229 ms under load) is about 40% of that. A clone needs roles that survive resets (a clone's ownership and grants name the template's role OIDs, and today's reset drops and recreates the roles) and a proof that a cloned database equals a fresh `migrate`: schema dump, security snapshot, marker, and provisioned credentials. The first iteration deferred it for the same reason. It is the largest single lever after this change and deserves its own change.
- **Web hosts.** 1,264 hosts at 0.78s each in the suite, 0.16s alone. Profiling should come before any change, for example an EventPipe trace of one collection. Sharing one host across a class's tests would change isolation in many files that other changes own.
- **The rules tests.** `OracleGoldenTests` (154s) and `SupportManifestTests` (about 110s, one full seed regeneration) are CPU-heavy during the CPU peak, but the assembly ends long before the integration assembly.

### 12. Evidence and acceptance

All gate runs hold the validate-profile lock and start at a 1-minute load under 3 (4-minute cap, then run and record the load). Slice A's history records every run, so the evidence is history lines plus the console summaries.

- **Slice A.** `pnpm run test:scripts` passes, including the new tests: record round trip; a failed write, through an injected writer that throws, that does not change the exit code; an interrupted record; a step or lane result with `signal: 'SIGINT'` that yields `interrupted` and one with `SIGKILL` that yields `failed`; collection keys and start and end offsets; failed-test entries with paths removed; flaky detection across two records of one clean commit; normal-load classification at the boundary; baseline with fewer than 3, exactly 3, and more than 10 records; a regression at 1.25× and +20s and none below either; a loaded run not compared; trimming at 1,000 lines; a malformed line skipped; Playwright report parsing with flaky and retried tests; and the `--collection-weights` output. Two gate runs append two records. The second prints no warning, and `pnpm validate:history` shows both.
- **Slice B.** The bind-loop result for both orders. Then three gate runs. Each has the base's per-assembly totals plus the orderer's own new tests in the integration assembly (the only count change, named in the evidence), zero failures, no new skips, and `retries: 0`. Record each run's total, the `dotnet` lane, the integration assembly, its last three collections to finish, the actual start order of the ten heaviest collections, where `operations-postgresql` ran, and any fixture retry the guard logged.
- **Slice C.** Three gate runs, with the same totals rule. Playwright stays on four workers unless six workers shorten the gate in all three runs with no flake; record the choice.
- **Slice D.** Each confirmed harness fix: the reproduction before, then three gate runs with no recurrence. The fixture flake's evidence belongs to slice B. Each handed-off flake: the diagnosis, recorded in the design and in a note to the orchestrator.
- **Acceptance.** After slice D, three consecutive quiet-machine gate runs on the merged branch, each classified as normal load by Decision 2 (a run that starts above the line after the 4-minute cap does not count and is repeated), each take at most 7m30s, with a median at or under 7m, the base's totals plus the orderer's tests, zero failures, and no new skips. `pnpm validate:history` shows those runs as the baseline and no regression.
- **CI.** CI is not run: nothing is pushed. Its jobs get the new collection order and the Playwright JSON report, and nothing else.

## Risks / Trade-offs

- **[Real-clock tests start in the busiest minutes]** → Decision 6's weight lever and the slice B evidence runs.
- **[Stale weights]** → They only reorder. `--collection-weights` regenerates them, and the summary shows drift.
- **[A shared history file grows or is corrupted]** → Trimmed at 1,000 lines, written only under the lock, and malformed lines are skipped and counted.
- **[Load at start misclassifies a run]** → The report shows every run's load, `--json` exposes the record, and only regressions in normal-load runs warn.
- **[`stack.test.mjs` is owned by another building change]** → Slices A and C wait for that change to narrow its claim (Decision 10).
- **[The 7m30s target misses]** → The estimate leaves little room: about 7m05s after slice B and about 6m45s after slice C, against a 7m median. Slice B's evidence comes first. If it shows less than a 2-minute gain, the plan stops for the owner before slice C, with the history as evidence.
- **[The fixture guard hides a real fault]** → It retries only a failed start, or a probe that does not answer as PostgreSQL within 5 seconds, at most three starts in all, logs each retry, and the evidence records them.

## Migration Plan

None. Developers run `pnpm validate` as before. The history file appears after the first run; deleting it only resets the baselines. Rollback is a revert of the slice merges.

## Open Decisions

None that block the plan. Owner choices are in the proposal's message to the orchestrator: whether to run slice B before or beside slice A, and whether to schedule the deferred template-clone change next.

## Plan Review Evidence

### Round 1 (2026-12-03)

Two independent general-purpose reviewers, read-only, with the source, the packages, and the raw measurements.

**Lane: gate script, history, governance, and spec delta.** Confirmed: the delta copies the main requirement whole and changes only the intended text; the history location and its write under the lock are correct; `change:claim` enforces the wait on `stack.test.mjs`.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | With `retries: 0` the flaky and retry fields are always empty, and the record keeps no failed tests, yet Decision 8 and slice D read failures from the history | Decision 1 records up to 20 failed tests per assembly and for Playwright, with paths removed; the report finds flakes as a failure then a pass on one clean commit; the spec names failed tests |
| 2 | Material | The record keeps only durations, so it cannot show the tail or the last collections to finish | Collections carry start and end offsets from `start-rtf` and `finish-rtf`; the integration assembly's last three to finish are recorded |
| 3 | Material | "Every run" cannot hold for a run stopped by SIGINT or SIGTERM, which skips `finally` | Decision 1 and task 2.2 handle both signals with an `interrupted` record; the spec says a run killed outright leaves none |
| 4 | Material | The `node --test` glob needs Node 21 and the repository pins 20.11.1 | Rejected: there is no `.nvmrc`; CI uses `node-version: "24"` and the Dockerfile `node:24.16.0` |
| 5 | Minor | The outcome and a prefix failure are underspecified | Outcome set by a flag at the end of the `try`; `failedLanes` names `prefix` |
| 6 | Minor | The six-line cap conflicts with the spec's one line per regression | The spec says at most six, largest first |
| 7 | Minor | Trimming is not atomic | Trim writes a temporary file and renames it |
| 8 | Minor | The default path must not follow `GRIMOIRE_VALIDATE_LOCK_DIR`; tests must not touch the real file | Path from `git rev-parse --git-common-dir`; every function takes the path |
| 9 | Minor | The collection key is ambiguous | Decision 6 states the key rule shared with `summarizeXunitReports` |
| 10 | Minor | Back-to-back reruns never enter a baseline; acceptance runs might not be normal load | Both gaps documented; acceptance runs must be normal load |
| 11 | Minor | Proving the unwritable path costs a full gate run | Covered by a unit test with an injected writer |
| 12 | Minor | Building slice B beside A conflicts with task 1.4 | Task 1.4 says how the first claim changes |
| 13 | Minor | Slice D's file list contradicts its no-test-edit rule | Decision 10 names harness files only |
| 14 | Minor | The report's trend is two numbers | The report prints the last 8 normal-load values |

**Lane: .NET test harness and flakes.** Confirmed: an assembly-level orderer sets the queue order under the conservative algorithm; display names are as the design keys them; moving `AccountExternalSignInPostgreSqlTests` is safe (per-test reset and migrate, per-instance services, port-0 issuers, a per-run environment variable name only); the plan keeps the harness rule.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | The first weight table cannot come from two records of 15 collections, and the new collection would have no weight and start last | Records keep 40 collections per assembly; slice B seeds the table from the measured reports after merging `main`, with the split seeded at about 220 and 235; `--collection-weights` says when it has fewer than 3 baseline runs |
| 2 | Material | The orderer's unit test changes the test count that slice B forbids changing | Expected totals are the base plus the orderer's tests, in the proposal, Decision 12, and tasks 3.6 and 6.1 |
| 3 | Material | The fixture flake hit both integration-only runs, yet was scheduled last | Moved into slice B, before its evidence runs; recorded in Recent Flakes |
| 4 | Material | The repro tests one order only; Testcontainers 4.16.0 has no host-address binding; a loopback bind alone only changes the error in the reverse order | Decision 8 reproduces both orders, adds a bounded connection guard to the fixture whatever the repro shows, and binds to loopback through `WithCreateParameterModifier` only if the forward order reproduces; the spec's harness list names replacing a disposable container |
| 5 | Minor | The key must be the fully qualified name; the orderer sets queue order only roughly; no `DisableParallelization` collection exists | Decision 6 states all three; slice B records the actual start order |
| 6 | Minor | The split is safe | No change |
| 7 | Minor | `main` has archived `add-mechanic-glossary` and added collections | Decision 10 updated; slice B re-measures after merging `main` (task 3.1) |
| 8 | Minor | Arithmetic: contention is a third of `migrate`, RSA about 40%; the clone's share is stated two ways; the in-gate saving is about 150s, not 2 to 3 minutes | Decision 11, Decision 9, the proposal, and the Scheduling Simulation now use the in-gate figures; Risks notes the thin margin |

### Round 2 (2026-12-03)

One independent general-purpose reviewer checked every round 1 change across the files, the rejected Node finding, and the revisions. Confirmed: the task references resolve, the slice order agrees everywhere, the spec delta is a full copy of the main requirement with only the intended edits, and the Node 24 pin makes the `node --test` glob safe.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | Releasing the lock and exiting on a signal would run the `exit` hook, orphan the lanes' children, and free the lock while they still act on `grimoire-validate`; `validate()` does not own `release` | The handler appends the record, removes itself, and re-raises the signal without releasing; the stale-lock reclaim frees the lock once registered processes end; a script test checks the lock survives |
| 2 | Minor | A signal during the `finally` append writes two records | A `recorded` flag checked by both paths |
| 3 | Minor | The record size was understated | 40 collections for the integration assembly, 10 for the others; trimmed at 1,000 lines to 500; sizes restated |
| 4 | Minor | The proposal's Impact still named test-file flake fixes and missed the fixture and the new harness allowance | Impact and Modified Capabilities updated |
| 5 | Minor | Task 6.1 still said "the base's totals" | Now "plus the orderer's tests" |
| 6 | Minor | "The same tests run" conflicts with the orderer's new tests | The spec says every test that ran before still runs, with the same assertions |
| 7 | Minor | The assembly attribute and orderer tests had no named files | `Harness/AssemblyAttributes.cs` and `Harness/LongestFirstCollectionOrdererTests.cs`, both inside `Harness/**` |
| 8 | Minor | The guard needed a replaceable container, a retry on any probe failure, and a place for its log; the probe catches only a misroute present at start | Decision 8 states all four |

### Round 3 (2026-12-03)

One independent general-purpose reviewer checked the round 2 changes. Confirmed: the re-raised signal skips `runLane`'s `exit` hook and leaves the lanes registered, so the stale-lock reclaim behaves as `docs/development/parallel-changes.md` says; the size numbers agree; the spec word-diff shows only intended edits; the new Harness files sit inside `Harness/**`; the fixture's container field can be made replaceable, and the probe runs before `ResetAsync`, where the misroute fails.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | The interrupt test had no seam: `validate()` runs Docker checks and the real prefix and empties `.tmp/validate`, and `test:scripts` runs inside a live gate, so a child gate would wipe that gate's logs | The handler is `installInterruptRecorder` in `validate-history.mjs`; the test runs a small child process with a scratch lock directory and history file, never `validate()` |
| 2 | Minor | Ctrl-C during a blocking prefix step records `failed` | A step or lane ended by SIGINT or SIGTERM records `interrupted`; `run()` carries the signal |
| 3 | Minor | Task 2.2 omitted removing the handlers before re-raising | Task 2.2 states the order; `finally` removes them too |
| 4 | Minor | The proposal said the only new tests are the orderer's | "The only new .NET tests" |
| 5 | Minor | Risks described the guard's retry more narrowly than Decision 8 | Risks matches Decision 8 |

### Round 4 (2026-12-03): Closeout

One independent general-purpose reviewer checked the round 3 changes against `scripts/stack/stack.mjs`. Confirmed: a script test already runs a child Node process with a scratch `GRIMOIRE_VALIDATE_LOCK_DIR`; importing `stack.mjs` has no side effects; only `withValidateLock`'s `finally` releases the lock, so a re-raised signal leaves it; the test never reaches `.tmp/validate`, `.tmp/e2e`, Docker, or the default history. **No material finding remains.** The minor findings were incorporated:

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Minor | `finally` cannot see a step's or lane's signal | `timedStep` and `runLane` store `signal` in their results; task 2.2 says so |
| 2 | Minor | The test child may exit before its handler runs | The child keeps its event loop alive with a timer |
| 3 | Minor | The child inherits the live gate's lock token | The child passes `env: {}` to `acquireValidateLock` |
| 4 | Minor | "At most three times" reads as four starts | "At most three starts in all" |
| 5 | Minor | No test for a signalled step | Slice A tests SIGINT yielding `interrupted` and SIGKILL yielding `failed` |
