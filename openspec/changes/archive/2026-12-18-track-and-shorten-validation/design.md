TL;DR: `pnpm validate` took 9m36s on a quiet machine on 2026-12-03, and the .NET lane set that length at 8m51s. A trial of the fix that looked best on paper, starting the longest xUnit collections first and splitting the longest, saved only about 45 seconds in a gate: starting the heavy collections together made each one slower, so the integration tests are limited by their total work, not their order. This change makes the gate remember its timings (a local JSONL history, a `pnpm validate:history` report, and a one-line warning on regressions), fixes a fixture flake that failed a collection in 2 of 6 runs of the integration assembly, and takes the cheap scheduling gains: about a minute, from 9m36s to about 8m30s on today's base. Getting to about 7 minutes needs less work per test: cloning a migrated template database (`migrate` is about a quarter of integration-test time) and cheaper per-test web hosts (about another quarter). The measurements are recorded here; that work is a follow-up change. A last slice fixes CI, which the first iteration's local tuning left timing out on GitHub's small runners: a pinned runner image, one test assembly at a time, and the integration tests in five parallel jobs with a check that every test runs exactly once.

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

### Orderer Trials

A measurement-only orderer, never committed, started collections by a 57-entry weight table taken from the 13:27 run, with `AccountExternalSignInPostgreSqlTests` in its own collection. It ran twice, then was reverted.

| Run (UTC) | Load at start | Result | Against random order |
| --- | --- | --- | --- |
| 14:16, integration only | 6.34 | 6m23s, 0 failures | 6m49s with default settings (7m04s and 7m06s with the thread settings below) |
| 14:25, the three lanes together, as in the gate | 2.92 | `dotnet` lane 8m07s (integration 8m03s, rules 2m24s, server 10s), `frontend` 4m30s, `stack` 2m44s, 0 failures | `dotnet` lane 8m51s, integration 8m47s |

In the gate the order saved about 45 seconds, not 150. Starting the heavy collections together made each slower: the collections' times summed to 6,512s against 5,252s, `accounts-postgresql` still took 462s after the split, `accounts-external-postgresql` took 371s against 222s inside the old collection, and `operations-postgresql` took 350s against 212s. With 14 slots the assembly cannot end before the sum over 14, 465s, and it ended at 482s. In the integration-only trial the tail was per-class collections the table had weighted from one run, such as `PlaytestWalkAzoriusTests`, weighted 8s, which took 87s and started at 295s. So the integration tests are throughput-bound: the order can win tens of seconds, and the minutes are in the work each test does (Decision 11).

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

In the gate, the split and the order together would take the assembly from 527s to about 375s, about 150 seconds, if each collection kept its measured length when it moved. The trials below show that it does not.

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
| Fixture connects to an HTTP server: `Received unknown response H for SSLRequest` | `PostgreSqlFixture.InitializeAsync` | 2 of this proposal's 6 runs of the integration assembly (13:27: `DeckReportServiceTests`, 16 tests; 13:53: the deck-import collection's three classes, 65 tests); not in the two gate-shaped runs | Harness: a port collision between Docker Desktop's published port and a test HTTP server (Decision 8) |
| `accessibility-matrix.e2e.ts:904` teardown timeout | the administrator rows, some under the `admin-jobs` lock | recent gates, per the orchestrator | Harness until shown otherwise; needs the failing log (Decision 8) |
| `JobRecoveryPostgreSqlTests.Case19…` and `Case20…` worker check-in timeout | `operations-postgresql` | recent gates; Case19 again in this proposal's `--max-threads 2x` run | Real-clock waits under load (Decision 8) |
| `JobLifecyclePostgreSqlTests.Case17RetryReplacesThePendingBackoffTriggerAndRunsOnce` (`executing`, expected `available`) | `operations-postgresql` | once, `index-rules-tests-by-number` | Real-clock race; passed 3 of 3 alone |
| `decks-journeys.e2e.ts:228` | Playwright | once, `close-commander-playtest-gaps` | Under load only; passed 12 of 12 alone |
| Frontend unit-test timeouts under load | Vitest | before the first iteration moved `frontend:check` into the prefix | Mitigated; none seen since |
| `analytics-*.e2e.ts` across UTC midnight | Playwright | 2026-12-02 | Fixed in its own session (`fix-analytics-e2e-tests`); not this change's |
| `WebReadinessPostgreSqlTests.RefusalFoundAfterStartupExitsTheWebProcessNonZero` | `persistence-postgresql` | 2026-11 and 2026-12-01 | Fixed by `2d0bee43`, which is on `main` |
| `AccountsPostgreSqlTests.WebStartedBeforeMigrateUsesCitextOnceTheGateOpensWithoutARestart` (`Pending`, expected `Open`) | `accounts-postgresql` | once, the acceptance runs on `32044542` (2026-12-18); passed on the next run of the same commit | The failure printed only the state `Pending`, not its reason, so this is inferred. Likely a release race: `migrate` holds its advisory lock on a dedicated, non-pooled connection and releases it only by closing that connection, which the server finishes asynchronously, so the test's single readiness check right after `MigrateAsync` can still see the lock (`migration_running`). Production's monitor polls again, so only this test's single check is exposed. Not this change's: an explicit `pg_advisory_unlock` before the close, or a retrying check in the test, goes to the Accounts feature's next change (the test's owner), or the next change to `PlatformMigrationRunner` |

## Goals / Non-Goals

**Goals:**

- Every run leaves a timing record. Anyone can see a slowdown from a command, without a measuring pass, and the gate itself says when a run was slow.
- Cut the gate's quiet-machine wall time by about a minute, from 9m36s to about 8m30s on today's base, with no loss of coverage. Each speed slice reports its measured gain against its own merge base: the median of its three gate runs against the median of three on the `main` it merged, with no failures and no lost tests. The sum of those gains is reported as this change's estimated saving; it is not a gate, because `main` keeps adding tests between slices. Acceptance on `main` is simple: no failures, no lost tests, and no regression against the run history. Leave a measured path to about 7 minutes (Decision 11).
- Remove the flakes whose cause is the harness.
- Make CI pass on its own runners: every job inside its timeout, every integration test in exactly one shard, and a pinned runner image.

**Non-Goals:**

- Changing production code, a test's assertions, the set of tests, or skips.
- Cloning a template database or reworking per-test web hosts (Decision 11 records why and what was measured).
- The Compose topology and its durable database. CI's job layout changes only as Decision 13 says.
- New dependencies.

## Decisions

### 1. The run history

Every `pnpm validate` that starts its first step appends one JSON line to the history file, whether it passes, fails, or is interrupted by SIGINT or SIGTERM. A refusal before the first step (a running stack, a held lock) writes nothing, and neither does SIGKILL. The direct `validate-lane` command writes nothing.

- **Where.** `grimoire-validate-history.jsonl` in the directory `git rev-parse --git-common-dir` names, beside the default validate-profile lock. The path is computed from Git directly, not from the lock directory, which `GRIMOIRE_VALIDATE_LOCK_DIR` can move. Every worktree of the clone appends to the one file, so a trend spans the worktrees the gates actually run in, and the file is outside every working tree, so it is never committed. The owner suggested `.tmp/`; `.tmp/` is per worktree and `validate()` empties `.tmp/validate` on every run, so it would split the history into a file per short-lived worktree. `GRIMOIRE_VALIDATE_HISTORY` points it elsewhere. Every reader and writer function takes the path as an argument, so the script tests always pass a scratch path and never touch the default.
- **When.** In `validate()`'s `finally` block, after the summary, while the run still holds the lock, so two runs never append at once. `outcome` is `passed` only when a flag set as the `try` block's last statement is set. Writing is one `appendFileSync` of one line. Any failure to read reports or write the line prints one note and never changes the gate's exit code.
- **Interrupted runs.** While the gate runs, `validate()` handles SIGINT and SIGTERM: it synchronously appends a record with outcome `interrupted`, built from the prefix results so far and whatever lane JSON files exist, removes its handlers, and re-raises the signal with `process.kill(process.pid, signal)`. It does not release the lock and does not call `process.exit`, so the process ends as it does today: the `exit` hook that terminates lanes does not run, lanes that are still alive stay registered under the lock, and the existing stale-lock reclaim frees it once every registered process has ended. A `recorded` flag, checked by both this handler and the `finally` block, keeps a run to one record, and the `finally` block removes the handlers. A step or lane that ended by SIGINT or SIGTERM also makes the outcome `interrupted`, since Ctrl-C reaches the whole process group and a blocked `spawnSync` step can fail before the handler runs: `run()` puts the child's signal on the error it throws, `timedStep` and `runLane` store that `signal` in their result entries, and the `finally` block derives `interrupted` from them. A step or lane killed by SIGKILL stays `failed`.
- **Testable without a gate.** The handler lives in `validate-history.mjs` as `installInterruptRecorder({ historyFile, buildRecord })`, returning a function that removes it. `validate()` only calls it. The script test runs a small child Node process, never `validate()`, that takes a validate lock in a scratch `GRIMOIRE_VALIDATE_LOCK_DIR`, installs the recorder with a scratch history file, keeps its event loop alive with a timer, and signals itself. It passes `env: {}` to `acquireValidateLock`, so the live gate's `GRIMOIRE_VALIDATE_LOCK_TOKEN` can never make it re-enter the real lock; the test then checks one `interrupted` record, a signal exit, and a lock directory that still exists. Nothing in the test touches `.tmp/validate`, `.tmp/e2e`, Docker, or the default history, because `test:scripts` runs inside a live gate's `stack` lane.
- **Size.** When the file passes 1,000 lines, the writer writes the newest 500 to a temporary file in the same directory and renames it over the history, so a crash mid-trim never loses the file. A passing run's record is about 10 KB (about 80 collections at about 130 bytes, plus steps and Playwright's lists); a run with many failures can reach about 40 KB. The file stays near 10 MB, which the warning reads once per run.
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
  | `dotnetTests` | each assembly's total, passed, failed, skipped, not-run, and seconds; every collection of the integration assembly that took 10 seconds or more (54 to 58 in the measured runs) and the 10 slowest of each other assembly, with name (Decision 6's key), test count, seconds, and start and end in seconds from the assembly's start (the earliest `start-rtf` and latest `finish-rtf` of its tests); the integration assembly's last three collections to finish; up to 20 failed tests per assembly, each with its name and the first line of its message, cut to 200 characters; `null` when no report was written |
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

- **The weights** are seconds, rounded to 5, for every integration collection whose time is 10 seconds or more. The orderer trial showed why all of them: a per-class collection left unweighted, or weighted from one run, starts late and becomes the tail, because collection times swing with what runs beside them (`PlaytestWalkAzoriusTests` took 8s and 11s in integration-only runs, and 90s and 87s in the gate and the gate-shaped trial). `pnpm validate:history --collection-weights` prints them as the median over the baseline runs (Decision 2); with fewer than 3 baseline runs it prints the latest passing record's times and says so in a header line. The first table cannot come from the history, since slice A leaves only two records: slice B seeds it from gate-shaped runs only, since integration-only runs understate gate times: the median of task 3.1's three base runs and this proposal's 13:17 and 14:25 runs. The split's two collections take their 14:25 times, about 370 for `accounts-external-postgresql` and 460 for `accounts-postgresql`, until the history has three runs of them. Without a seed the new collection would start last and become the tail. A stale weight only costs time; it never changes which tests run or what they assert. The validate summary's slowest-collection list shows when the table has drifted.
- **What the orderer controls.** xUnit queues each collection in the orderer's order, and each waits for one of the `maxParallelThreads` slots, so the start order follows the table only roughly. Slice B's evidence records the actual start order from the record's start offsets. No collection in the repository sets `DisableParallelization`; one that did would run after every parallel collection whatever the order.
- **Why a table, not a rule.** The orderer receives only collections, not their test counts, and a collection's length depends on its tests' setup, not on how many there are. `DeckTransportContractTests` has no fixture yet runs for three to four minutes.
- **Real-clock collections.** Starting `operations-postgresql` first puts its real-clock tests in the most loaded minutes. The evidence runs in Decision 12 watch for its known flakes. If they fail more often, its weight drops so it starts after the CPU peak, and the evidence records that.
- **The rules and server test assemblies** keep the default order. Both finish well inside the integration assembly.
- **CI** gets the same order, since it runs the same assembly.

### 7. A collection for the external sign-in tests

`AccountExternalSignInPostgreSqlTests` moves from `accounts-postgresql` to a new collection, `accounts-external-postgresql`. The new collection is defined in `tests/Grimoire.Server.IntegrationTests/Accounts/AccountsExternalPostgreSqlTestGroup.cs`, an `ICollectionFixture<PostgreSqlFixture>` with its own container, as the first iteration's split did. Only the class's `[Collection]` attribute changes. The class shares no static state with the rest of `accounts-postgresql`: it starts its own OIDC issuers on port 0, and its time provider and mailer are per instance.

That leaves the two parts at 89s and about 130s alone, and 200s and 165s in the integration-only run. The simulation puts the assembly at 271s, where it meets the sum-over-14 floor, so further splits would not pay until the total work falls.

### 8. Flakes

- **The fixture that reached an HTTP server.** This one comes first, in slice B, because it failed a collection in 2 of 6 runs of the integration assembly and slices B and C each need three runs with zero failures. Docker Desktop publishes a container's port on the wildcard address, and it picks that port inside its VM without seeing the Mac's listeners. On macOS a socket with `SO_REUSEADDR`, which .NET sets on Unix, may bind `127.0.0.1:p` while a wildcard listener holds `p`, and loopback connections then reach the more specific socket. That can happen in either order: a test server bound to `127.0.0.1:0` is handed a port Docker already publishes, or Docker publishes a port that an HTTP listener on `127.0.0.1` already holds (another worktree's dev server, or this suite's child web processes, such as `Operations/WorkerProcessTests.cs`, which picks a port, frees it, and hands it to a child).
  - **Reproduce both orders** with a small bind loop, and record which reproduces.
  - **Guard the fixture, whatever the repro shows.** `PostgreSqlFixture` builds its container from a builder method into a replaceable field instead of the `readonly` inline one. After the container starts, it opens one Npgsql connection with a 5-second timeout. On any exception from the start or that probe, it disposes the container and builds and starts a new one, up to three attempts, then fails with the last error. Each retry writes one line naming the collection, the attempt, and the error's first line, to standard error and to `.tmp/validate/fixture-retries.log`, which `pnpm validate` clears when it starts. The file is needed because `dotnet test` shows the test app's output only when a test fails, so in a passing gate a retry reaches no log otherwise (found in slice B). This changes only how the fixture reaches its disposable database. The probe catches a misroute present at start, which is the reverse order; a misroute that begins mid-collection is covered only by the loopback bind below.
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
| 2 | Longest-first order plus the external sign-in split (Decisions 6 and 7) | About 45s off the `dotnet` lane, measured in one gate trial (Orderer Trials); a full weight table may add a little. The simulation's 150s does not hold, because the collections slow each other | Low: scheduling only; real-clock tests start in the busiest minutes | Yes, slice B |
| 3 | Move the EF checks to the `stack` lane | 4s off the critical path | Low | Yes, slice C |
| 4 | Run `dotnet format` beside `frontend:check` in the prefix | About 18s | Low: neither reads the other's output | Yes, slice C |
| 5 | Playwright on 6 workers | 45s alone (194s to 149s); in the gate only if the `frontend` lane sets the length | Medium: more load during the CPU peak | Yes, slice C, only if Decision 12's runs show the gain and no flake |
| 6 | Fix the harness flakes (Decision 8) | A rerun avoided is about 10 minutes | Low | Yes: the fixture flake in slice B, the rest in slice D |
| 7 | Clone a migrated template database instead of `migrate` per test (the largest lever left: the work, not the order, sets the assembly's length) | `migrate` is 905 of 3,790 collection-seconds (24%); a clone would save up to about 0.6s of each 0.79s call, about 700 collection-seconds (18%) | High: needs proof that a clone equals a fresh `migrate` (schema, grants, marker, credentials) and stable roles across resets | No: deferred (Decision 11) |
| 8 | Cheaper per-test web hosts | Host creation is 987 of 3,790 collection-seconds; 0.16s alone against 0.78s in the suite, so contention, not the host's own work, dominates | Medium: needs profiling first | No: deferred (Decision 11) |
| 9 | Shorten `ReadinessAnswersWithinTheCapForAnUnroutableCatalogHost` (123s, mostly waiting for an unroutable connection's 60-second timeout) | Nothing until the assembly falls near 2 minutes | Low, but it edits a test's input | No: deferred |
| 10 | Speed up `test:scripts` (70s, three `staple-coverage` tests at about 22s each) | Nothing: the `stack` lane is not on the critical path | Low | No |
| 11 | Size CI for its runners: pinned image, one assembly at a time, five integration shards, a shard-coverage check, and four browser shards (Decision 13) | Takes CI from a 30-minute timeout to an expected 15 to 20 minutes per run; no local saving | Low: CI only; needs a push the owner approves | Yes, slice E |

### 10. Write sets and coordination

- **Owned:** `scripts/stack/validate-history.mjs`, `scripts/stack/validate-history.test.mjs`, `tests/Grimoire.Server.IntegrationTests/Harness/**`, `tests/Grimoire.Server.IntegrationTests/Accounts/AccountsExternalPostgreSqlTestGroup.cs`, and `tests/Grimoire.Server.IntegrationTests/Accounts/AccountExternalSignInPostgreSqlTests.cs`.
- **Shared:** `scripts/stack/stack.mjs`, `package.json`, `src/frontend/playwright.config.ts`, and `docs/development/development.md`.
- **Shared for slice B:** `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, for Decision 8's guard. `add-mechanic-glossary` shared `Persistence/**` on this branch's base; `main` has since archived it (`135a1542`), so the file is contested only if another building change shares it when slice B is claimed.
- **Added in slice D:** only the harness files a confirmed cause names, such as the `admin-jobs` lock or teardown helper under `src/frontend/e2e/support/` for `accessibility-matrix.e2e.ts:904`. No test file is added: slice D edits no test body.
- **Re-measure after merging `main`.** `main` has added collections and tests since `2483198a`. Slice B takes the base totals and the seed weights from a gate run on the merged base.
- **`scripts/stack/stack.test.mjs`.** `adopt-independent-change-conventions` owns it while its slice D builds, and shares `stack.mjs` and `package.json`. Slices A and C edit `stack.test.mjs` (its source-shape tests pin `validatePrefix()`, the lanes, and the summary), so they start only after that change narrows `owned` to drop `stack.test.mjs`; then this change shares it. The `test:scripts` list: if adopt's task 5.4 (`node --test "scripts/*/**/*.test.mjs"`) has landed, `validate-history.test.mjs` is picked up by the pattern; if not, slice A adds it to the list in `package.json`.
- **Slice E** owns `.github/workflows/ci.yml`, `scripts/ci/check-integration-shards.mjs`, and `scripts/ci/check-integration-shards.test.mjs`, which no other change claims, and shares `docs/architecture.md` (Delivery Gates) and `package.json` (`test:scripts`). It touches no file slices A to D touch except `package.json`, so it may build beside them once approved.
- **No overlap in requirements.** `adopt-independent-change-conventions` adds "Feature-Owned Stack Verification Checks" and `add-mechanic-glossary` modifies "Playtest Diagnostics" in `delivery-and-operability`; this change modifies only "Compact Validation Gate".
- **Slices** run in order A, B, C, D on `change/track-and-shorten-validation/<a…d>` branches, each merged before the next, because A's history measures B and C. Slice B touches no file A or C touches, so it may build beside A if the owner wants it sooner; its evidence then runs after A merges. Task 1.4 says how the first claim changes then.

### 11. Deferred levers

- **Template clone.** About a third of `migrate`'s 0.79s average is contention; alone it is 0.53s, and RSA-3072 key generation (median 229 ms under load) is about 40% of that. A clone needs roles that survive resets (a clone's ownership and grants name the template's role OIDs, and today's reset drops and recreates the roles) and a proof that a cloned database equals a fresh `migrate`: schema dump, security snapshot, marker, and provisioned credentials. The first iteration deferred it for the same reason. It is the largest single lever after this change and deserves its own change.
- **One PostgreSQL server per test run.** Each of the 30 fixture collections starts its own PostgreSQL container, and locally all of them run inside Docker Desktop's VM, capped at 10 CPUs and 16 GB; the VM used 250 to 500% CPU during the gate's peak. One server, or a small pool, with a database per collection would start a few containers instead of 30, take load off that cap, and is the natural home for the template clone above (`CREATE DATABASE … TEMPLATE`). Container start time per collection was not measured; the follow-up change measures it first, and keeps each collection's database, roles, and marker as isolated as today's per-container setup.
- **Web hosts.** 1,264 hosts at 0.78s each in the suite, 0.16s alone. Profiling should come before any change, for example an EventPipe trace of one collection. Sharing one host across a class's tests would change isolation in many files that other changes own.
- **The rules tests.** `OracleGoldenTests` (154s) and `SupportManifestTests` (about 110s, one full seed regeneration) are CPU-heavy during the CPU peak, but the assembly ends long before the integration assembly.
- **Split the accessibility matrix.** In the browser shards (Decision 13), each `accessibility-matrix.e2e.ts` group runs on one worker while the shard's other worker idles, so those two groups set the browser job's length. Running the file's per-theme `describe` blocks in parallel, or splitting the file, would let both workers share it, once its tests are shown not to depend on order or share a locked account.
- **Build the integration tests once in CI** (owner, 2026-12-04: "tee up the second one for later"). One job builds `tests/Grimoire.Server.IntegrationTests` in Release and uploads its output as an artifact, and the five shards download it instead of each building it. That saves about 7 to 8 runner-minutes a run, against about 30 to 60 seconds of wall time before the shards can start, and adds an artifact hand-off that must carry the exact build.

### 12. Evidence and acceptance

All gate runs hold the validate-profile lock and start at a 1-minute load under 3 (4-minute cap, then run and record the load). Slice A's history records every run, so the evidence is history lines plus the console summaries.

- **Slice A.** `pnpm run test:scripts` passes, including the new tests: record round trip; a failed write, through an injected writer that throws, that does not change the exit code; an interrupted record; a step or lane result with `signal: 'SIGINT'` that yields `interrupted` and one with `SIGKILL` that yields `failed`; collection keys and start and end offsets; failed-test entries with paths removed; flaky detection across two records of one clean commit; normal-load classification at the boundary; baseline with fewer than 3, exactly 3, and more than 10 records; a regression at 1.25× and +20s and none below either; a loaded run not compared; trimming at 1,000 lines; a malformed line skipped; Playwright report parsing with flaky and retried tests; and the `--collection-weights` output. Two gate runs append two records. The second prints no warning, and `pnpm validate:history` shows both.
- **Slice B.** The bind-loop result for both orders. Then three gate runs. Each has the base's per-assembly totals plus the orderer's own new tests in the integration assembly (the only count change, named in the evidence), zero failures, no new skips, and `retries: 0`. Record each run's total, the `dotnet` lane, the integration assembly, its last three collections to finish, the actual start order of the ten heaviest collections, where `operations-postgresql` ran, and any fixture retry the guard logged in `.tmp/validate/fixture-retries.log`.
- **Slice C.** Three gate runs, each with the totals of the `main` it merged (from the history) and no test lost; report its median gain against three runs on the `main` it merged (from the history where it has them). Playwright stays on four workers unless six workers shorten the gate in all three runs with no flake; record the choice.
- **Slice D.** Each confirmed harness fix: the reproduction before, then three gate runs with no recurrence. The fixture flake's evidence belongs to slice B. Each handed-off flake: the diagnosis, recorded in the design and in a note to the orchestrator.
- **Acceptance.** After slice D, three consecutive quiet-machine gate runs on `main`, each classified as normal load by Decision 2 (a run that starts above the line after the 4-minute cap does not count and is repeated), pass with the totals of the `main` they run on, zero failures, and no new skips. `pnpm validate:history` shows no regression in them. The design records slices B and C's measured gains and their sum as the estimated saving.
- **Slice E.** Acceptance is simple: CI's wall time before and after on the slice's own base, no failures, and no lost tests. Before is the run of the unchanged workflow on the slice's merge base (an existing run on that commit, or one pushed first); a run stopped by the 30-minute timeout counts as at least 30 minutes. After is a green run of the slice on the same base, with every job inside its timeout and the shard check passing. Record both wall times, each job's `nproc`, memory, and duration, and the 503 diagnosis.
- **CI for slices A to D.** Their jobs get the new collection order and the Playwright JSON report, and nothing else.

### 13. CI sized for its runners (slice E)

The first iteration tuned the harness for this 14-core machine and never ran CI: its design assumed 4-vCPU runners and accepted uncapped xUnit parallelism on CI as unverified. The last CI run, on `main` at 2026-12-02 14:06 UTC, shows the cost:
- **Backend timed out at 30 minutes.** Build about 5½ minutes, server tests 33s, rules tests 7m48s against 2m24s locally, and the integration tests still running after 24 minutes.
- **Two integration tests failed shortly before the timeout.** `SpaHostingTests.ShellIsServedWithRevalidationForDefaultFileAndFallback` returned 503 for `/INDEX.HTML` and `/Index.html`.
- **The browser job failed in 19 seconds.** `ubuntu-latest` is now Ubuntu 26.04, where Playwright 1.58.2 cannot install Chromium.

The integration collections sum to 3,800 to 6,500 CPU-heavy seconds, which no small runner finishes in 30 minutes however it is scheduled, and each extra collection's container and `migrate` cost more where few run at once.

- **Measure the runner and set parallelism from it.** Every job's first step prints `nproc` and total memory. GitHub documents 2 vCPUs for a private repository's standard Linux runner; slice E's evidence records the real figure. Every `dotnet test` step passes `--max-threads $(nproc)`, so xUnit's parallelism comes from the measured cores on purpose rather than by inheriting a default tuned on this machine, and the log shows the value used.
- **Pin the image.** Every job uses `runs-on: ubuntu-24.04`, which fixes the browser job and stops an unannounced image change from moving timings. Moving to a newer image is a later, deliberate change once Playwright supports it.
- **One test assembly at a time.** `backend` keeps format, the Release build, the rules and server test assemblies, run as two `dotnet test --project` steps one after the other, and the EF checks. It no longer runs the integration tests. The `stack.test.mjs` tests that pin `ci.yml` (the EF check loop and the restart-gates order) keep passing.
- **Shard the integration tests.** A new `integration` job runs a five-way matrix. Each shard checks out, restores with the NuGet cache, builds Release, and runs only `Grimoire.Server.IntegrationTests` with xUnit v3's namespace filters. In xUnit v3 3.2.2, `--filter-namespace` and `--filter-not-namespace` match the exact namespace only, so each root is passed twice, as `X` and `X.*`; for example shard 1 passes `--filter-namespace Grimoire.Server.IntegrationTests.Playtesting --filter-namespace 'Grimoire.Server.IntegrationTests.Playtesting.*'`, and shard 5 passes `--filter-not-namespace` with both forms of all seven roots. A local listing with these filters gives 622, 1,422, 573, 1,158, and 909 tests, which sum to the full 4,684:

  | Shard | Namespaces under `Grimoire.Server.IntegrationTests` | Collection-seconds in the 13:17 gate |
  | --- | --- | --- |
  | 1 | `Playtesting` | 989 |
  | 2 | `Catalog` | 885 |
  | 3 | `Accounts`, `Operations` | 1,015 |
  | 4 | `Decks`, `Persistence`, `Http` | 1,117 |
  | 5 | everything not in shards 1 to 4, by `--filter-not-namespace` | 1,245 (`Analytics`, `Collection`, `Diagnostics`, and the rest) |

  Shard 5 is the complement, so a new namespace lands there and is never lost. Each shard uploads its xUnit report under its own name with `if: always()`, the matrix sets `fail-fast: false`, and each keeps a 30-minute timeout. The collection-seconds above come from one run; the 14:25 report gives 1,160, 782, 1,668, 1,396, and 1,445 for the same split, and `deck-catalog-postgresql` spans shards 2 and 5, so it starts its fixture in both. If any shard's tests take more than 20 minutes in the evidence runs, move one root to the lightest shard and record it.
- **Prove that no test is lost.** After the shards, a `integration-shards` job runs `scripts/ci/check-integration-shards.mjs`. It reads the five reports and a full listing from `dotnet test --project tests/Grimoire.Server.IntegrationTests --no-build --list-tests json`, taken in shard 1 before it runs. It keys each test by `Namespace.Class.Method` (the display name cut at the first `(`, after unescaping), because a display name can repeat or carry a fresh GUID per discovery. It fails when any key's count across the five reports differs from the listing's, or when a key appears in two shards. The script parses each `<test>` element itself (`summarizeXunitReports` reads only assemblies and collections), and has its own tests, including a repeated display name, a GUID display name, escaped quotes, a missing test, and a duplicated test, in `scripts/ci/check-integration-shards.test.mjs`, and runs in `test:scripts`.
- **The 503s.** Diagnose from shard 4's log (the `Http` namespace) whether readiness or catalog state answers 503 under CI's load. Fix it if the cause is harness, such as a readiness wait or a fixture; otherwise hand it to the owning feature with the diagnosis, as Decision 8 does. If it does not recur, record that with the run links.
- **Cost.** A shard skips `dotnet format` (3m04s in the last run) and needs about 3 minutes to set up and build (the Release build took 2m19s). The whole workflow then uses roughly 125 runner-minutes a run: five shards at about 13, backend about 12, four browser shards at about 10 (one browser job took 19), image 5, and frontend 4. Those minutes are metered for a private repository, which bears on how often to push. Building once and passing binaries between jobs as artifacts would cut that; it is deferred (Decision 11, "Build the integration tests once in CI", whose saving is an estimate).
- **The browser job runs in four shards** (owner, 2026-12-04: "Yes, shard it"). On a 2-core runner the whole suite set the workflow's length: run 47332719571 spent 2m10s staging the release and starting the stack, then 16m10s on 874 tests over two workers, 31.3 worker-minutes in all, and the job took 19 minutes against about 12.5 for the integration shards. Each shard is its own runner, staging the release and running `playwright test --shard=N/4`, so each starts its own disposable stack and `withLock` stays within one machine as before. Playwright splits the 50 test groups (one per file and project, because `fullyParallel` is off) by test count: 219, 219, 218, and 218 tests, together the whole listing. The accessibility matrix is one file but two groups, one per project (219 and 218 tests, about 7 minutes each on one worker), and each fills a shard of its own; the other 24 files fill the other two. So the job should take about 10 minutes, set by the two matrix shards. The delta spec's "exactly one shard" rule is about splitting a .NET test assembly and its runtime check; `--shard` divides the same deterministic list on every runner by construction, so the browser shards have no runtime check, and task 6.9 records the one-time proof. The shards cost about three runner-minutes each in setup. Only shard 1 saves the Playwright cache; each shard uploads its own failure artifacts.
- **Build only what a job runs** (owner, 2026-12-04). Each shard restores and builds only `tests/Grimoire.Server.IntegrationTests`, which brings the server, the rules library, and the operations spike host it references; `backend` builds only `tests/Grimoire.GameRules.Tests` and `tests/Grimoire.Server.Tests`, which bring both libraries and keep the server's OpenAPI drift gate. Between them every project still compiles. The shards also skip `dotnet tool restore`, which nothing they run needs. The browser job already publishes only the server, and the image job builds only the Dockerfile.
- **Caches that save** (owner, 2026-12-04). The NuGet cache never hit before this slice: `actions/cache` saves only after a successful job, and every job holding it had failed or timed out, so those runs logged `Cache not found` and no `nuget-` entry existed. (Run 47332719571's `backend` passed and so saved one under the old step; the next run with the same key restores it exactly and skips the save, so the save evidence needs a run whose key changes, or the first run on `main`.) After a partial restore the NuGet cache keeps the old packages under the new key, so it grows until its key's prefix changes; the pnpm store is pruned before its save. Each cache now restores with `actions/cache/restore` and saves with `actions/cache/save` as soon as what it holds is complete, whatever the job does later, from one job only: NuGet from `backend` after the whole solution's restore, the pnpm store from `frontend` after its install, keyed on `pnpm-lock.yaml`, and Playwright's browsers from browser shard 1, keyed on the runner image and the Playwright version, with `install-deps` still run every time for the OS packages. The other jobs restore only, so no job saves a partial store under the full key. setup-node's own package-manager cache stays off for a stated reason: it needs pnpm on the path before setup-node runs, and pnpm comes from Corepack after it.
- **Runs need a push.** CI runs on pushes to `main` and on pull requests. Slice E's evidence needs the owner's approval, through the orchestrator, to push `change/track-and-shorten-validation/e` and open a pull request, or to push `main`, and to re-run a workflow if needed (also a GitHub write). Nothing is pushed or re-run without it.
- **The local gate is unchanged.** `pnpm validate` keeps its lanes and its local tuning; this slice changes only CI.

## Risks / Trade-offs

- **[Real-clock tests start in the busiest minutes]** → Decision 6's weight lever and the slice B evidence runs.
- **[Stale weights]** → They only reorder. `--collection-weights` regenerates them, and the summary shows drift.
- **[A shared history file grows or is corrupted]** → Trimmed at 1,000 lines, written only under the lock, and malformed lines are skipped and counted.
- **[Load at start misclassifies a run]** → The report shows every run's load, `--json` exposes the record, and only regressions in normal-load runs warn.
- **[`stack.test.mjs` is owned by another building change]** → Slices A and C wait for that change to narrow its claim (Decision 10).
- **[The minute does not materialise]** → The estimate is about 45s from slice B (one trial against one run) and about 22s from slice C (EF checks 4s, format beside `frontend:check` 18s). If slice B's measured gain is under 30 seconds, the plan reports to the owner before slice C, with the history as evidence. The saving is reported, not gated; the history keeps the next creep visible either way.
- **[A shard filter drops a test]** → Shard 5 is the complement of the others, and the `integration-shards` job fails unless every listed test ran exactly once.
- **[CI minutes]** → About 125 runner-minutes a run for the whole workflow, in up to 13 jobs at once; the build-once alternative is recorded if that matters.
- **[This change stops short of 7 minutes]** → By design: the trials show the remaining minutes are in per-test work. The history this change adds measures that follow-up change.
- **[The fixture guard hides a real fault]** → It retries only a failed start, or a probe that does not answer as PostgreSQL within 5 seconds, at most three starts in all, logs each retry, and the evidence records them.

## Migration Plan

None. Developers run `pnpm validate` as before. The history file appears after the first run; deleting it only resets the baselines. Rollback is a revert of the slice merges.

## Open Decisions

None. The owner decided on 2026-12-03 through the orchestrator ("Approve both"): about a minute off (about 8m30s) is this change's target, with the template-clone change scheduled next; slice B runs after slice A; the history file lives in the Git common dir. Slice E is approved ("CI slice only"), and each push, pull request, or CI re-run needs its own owner approval.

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

### Round 5 (2026-12-03): After The Orderer Trials

The orderer trials (Measured Baseline) cut slice B's expected saving from about 150s to about 45s, so the targets, the stop rule, and the weight source were revised and reviewed again. One independent general-purpose reviewer checked the new numbers against the raw run data and confirmed all of them: the 45s, the summed 5,252s and 6,512s, the per-collection times, the 465s floor, and the flake frequency. It also confirmed that no old 7-minute or 150-second claim remains current.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | The 8m30s median bar equals the point estimate, rests on one run against one run, and a 30-second stop rule lets slice B pass and the change then fail acceptance | Acceptance is relative to a base of three gates on the merged base (task 3.1): median at least 60s below the base median, no run slower than it. The stop rule is a slice B gain under 40s, since slice C adds at most about 20s. Goals, Decision 12, Risks, tasks 3.6 and 6.1, and the proposal agree |
| 2 | Minor | The flake frequency was worded three ways | "2 of 6 runs of the integration assembly (2 of the 4 integration-only runs)" |
| 3 | Minor | The trial table compared against runs with non-default thread settings | The default-settings comparison is 6m49s; the others are labelled |
| 4 | Minor | The Azorius example was misworded; integration-only runs understate gate times | Corrected; weights are seeded from gate-shaped runs only |
| 5 | Minor | The split's seed weights were stale | Seeded at about 370 and 460, from the 14:25 trial |
| 6 | Minor | Status lines still said four rounds | Updated |

### Round 6 (2026-12-03)

One independent general-purpose reviewer checked the round 5 changes. Confirmed: the TL;DR, the Orderer Trials, Decision 6's seeds and task 3.3, Decision 9, the Risks stop rule and task 3.6, and Open Decisions agree, and the spec delta holds no figures.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | Acceptance compares against task 3.1's base, but slices merge to `main` one by one, so tests that land meanwhile break the totals rule and skew the comparison | Acceptance runs on a closeout branch cut from task 3.1's base commit with slices A to D applied (Goals, Decision 12, task 6.1, proposal) |
| 2 | Minor | A 40-second stop line leaves a 2-second margin, and a failed acceptance had no next step | Risks says a 40 to 45 second gain goes ahead knowing the margin; a failed acceptance stops for the owner (task 6.1) |
| 3 | Minor | Slice C's saving was stated as 25 and 20 seconds | About 22 seconds in both places |
| 4 | Minor | Status lines claimed review closed before round 6 was recorded | Set after the closing round |

### Round 7 (2026-12-03)

One independent general-purpose reviewer checked the round 6 changes. Confirmed: Goals, Decision 12, Risks, tasks 3.6 and 6.1, and the proposal agree on the arithmetic (40s plus 22s reaches 60s), and the spec delta holds no figures.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | The closeout branch cannot be built as written: slice A is already in the base, later slices bring newer `main` with them, and their patches may not apply to an old base | The closeout branch is dropped. Acceptance adds slice B's gain against its own base and slice C's critical-path gain read from its step times; the final runs on `main` prove only no failures, no lost tests, and no regression |
| 2 | Minor | A closeout branch had no defined status | Moot: there is no closeout branch |
| 3 | Minor | Slice C's runs could not meet the base's totals once `main` moved | Slices C and D, and the final runs, use the totals of the `main` they merged |
| 4 | Minor | Building slice B beside A changes what task 3.1's base holds | Task 3.1 runs after slice A has merged |

### Round 8 (2026-12-03)

One independent general-purpose reviewer checked the round 7 changes. Confirmed: no closeout-branch reference remains outside these tables, and the Risks stop rule and failed-acceptance sentence match tasks 3.6 and 6.1.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | Slice C's gain had no formula; crediting all of `format`'s time overcounts, since running beside `frontend:check` saves only the overlap and both slow down together | Goals defines it: median of `format` plus `frontend:check` in task 3.6's runs, minus the median of the longer of the two in slice C's runs, plus the median EF-check time in task 3.6's `dotnet` lanes; Decision 12 and task 6.1 point to it |
| 2 | Minor | Task 4.2 did not keep the two steps as separate entries | Task 4.2 keeps each as its own step and time |
| 3 | Minor | "Its three runs" was ambiguous among task 4.3's six | Task 4.3 records the step times of the three runs on the chosen worker count |
| 4 | Minor | The proposal said both gains are measured against a base; status lines were stale | Proposal reworded; status lines set at closeout |

### Round 9 (2026-12-03): Closeout

One independent general-purpose reviewer checked the round 8 formula. It found one material and three minor problems, all in the cross-slice formula: it compared runs on two different merged bases, the tasks recorded the wrong inputs, the EF median could be read two ways, and the step names did not match the recorded labels.

The orchestrator then directed, on 2026-12-03, that the acceptance proof be simplified rather than tightened further, since rounds 5 to 8 had each fixed the same cross-slice arithmetic and opened a new gap. The plan now has each speed slice report its median gain against three runs on its own merge base, with no failures and no lost tests. It reports the sum of those gains as an estimated saving, not a gate. Acceptance on `main` is no failures, no lost tests, and no regression against the run history (Goals, Decision 12, Risks, tasks 3.6, 4.3, and 6.1, and the proposal). With the formula removed, all four round 9 findings no longer apply. The simplified rule cannot let a lost test or a regression through: per-slice and final runs check totals, failures, and skips, and `validate:history` checks regressions.

**No material finding remains. Plan review is closed.**

### Round 10 (2026-12-03): CI Slice

The owner asked for a CI slice ("CI slice only", relayed by the orchestrator): sharded integration tests, one test assembly at a time, parallelism from the runner's measured cores, and simple acceptance (CI wall time before and after on its own base, no failures, no lost tests). One independent general-purpose reviewer checked it against `ci.yml`, the last CI run's logs, and a local test listing. Confirmed: the spec delta, AGENTS.md, and the no-push gate agree; no active change claims `ci.yml` or `scripts/ci/**`; pinning `ubuntu-24.04` fixes the logged Playwright install failure.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| 1 | Material | xUnit v3's namespace filters match the exact namespace only, so shard 5 would get 3,119 of 4,684 tests | Each root is passed as `X` and `X.*`; the local listing then gives 622, 1,422, 573, 1,158, and 909 tests, summing to 4,684 |
| 2 | Material | Matching by display name fails on correct runs: repeated names, a GUID per discovery, escaped quotes | The check keys by `Namespace.Class.Method`, compares counts, and is tested on those cases |
| 3–9 | Minor | `summarizeXunitReports` cannot be reused; `--list-tests` takes a value; build and run cost; one-run shard table; browser job fallback; workflow details (`fail-fast`, `if: always()`, per-assembly steps, `stack.test.mjs` pins); re-runs need approval and a no-recurrence record for the 503s | Each incorporated in Decision 13 and tasks 6.1 to 6.5 |

**No material finding remains.**

## Implementation Review

### Slice A (2026-12-03)

One independent general-purpose reviewer read the slice against Decisions 1 to 5 and 12 and the spec delta, then a second confirmation pass checked the fixes. Each pass ran `validate-history.test.mjs` and `stack.test.mjs` twice; the confirmation pass ran the two signal-test groups 15 more times with no failure.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Material | A signal that arrived during a blocking prefix step (`spawnSync`) waited until the lanes began, or was lost when the prefix failed, so the run could be recorded as `failed` instead of `interrupted` | `yieldToSignals()` runs before each prefix step, before the lanes, and in `finally` before the record is written; a child-process test proves the record is `interrupted`, with a negative control, and `stack.test.mjs` pins the three yields |
| 2 | Minor | The path scrubber matched a sibling folder sharing the root's prefix and missed some roots | It needs a token boundary and covers more roots, including `/usr`, `/etc`, `/srv`, `/workspaces`, and file URLs |
| 3 | Minor | A failed trim was silent | `appendRecord` prints that the history could not be trimmed; a failed append still prints that the record could not be written |
| 4 | Minor | The interrupt tests did not rule out a timeout kill | They assert that no spawn error occurred |
| 5 | Minor | The history-path test did not compare with Git | It compares with `git rev-parse --git-common-dir` |
| 6 | Minor | The docs did not mention the `.tmp/` fallback | Added to `docs/development/development.md` |
| 7–9 | Minor, not acted on | A `file://` URL inside the repository is shortened oddly (`file://src/a.ts`; nothing leaks); a throw in `printSummary` would skip the record (pre-existing code that does not throw); the blocked-step test copies `validate()`'s shape, so it stays paired with the `stack.test.mjs` pins | Left for a later change; the first is cosmetic |

**No material finding remains.**

Evidence, on `change/track-and-shorten-validation/a` from `main` at `f808829e`:
- `pnpm run test:scripts`: 514 passed, 0 failed, including the injected-writer failure case.
- Gate 1, 16:27Z: passed, 12m08s, load 9.34 on 14 CPUs at start, so it was recorded as heavy and not compared.
- Gate 2, 17:00Z: passed, 9m55s, load 3.58, normal; it printed no warning (no baseline yet). Lanes: `dotnet` 9m09s, `frontend` 5m07s, `stack` 2m51s, prefix 46s. .NET: 7,142 tests, 0 failed, 0 skipped; Playwright: 874.
- `pnpm validate:history` lists both runs, the trend per lane and step, the slowest collections and spec files, and "no regressions against the baseline".
- `pnpm check:naming`, `pnpm check:write-set`, and `git diff --check`: clean.

### Slice B (2026-12-03)

One independent general-purpose reviewer read the slice statically (no builds, since timing gates were running) against Decisions 6 to 8 and 12.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Material | A test-only injected probe failure, used to exercise the retry by hand, was left in `PostgreSqlFixture` | Removed before any evidence gate ran with it; every gate below ran without it |
| 2 | Minor | The final failed attempt's container is left for the fixture's dispose | Not changed: xUnit disposes a fixture whose initialization throws, and that disposes the container |
| 3 | Minor | The retry also caught `OperationCanceledException` | The filter excludes it |
| 4 | Minor | A failed dispose of the failed container would hide the start error | The dispose is wrapped; its error goes to standard error |
| 5 | Minor | `ContainerStartAttempts` sat among the mutable fields | Moved to the constants |
| 6 | Minor | Decision 8 did not say where retries are recorded | Decision 8 and 12 name `.tmp/validate/fixture-retries.log`: `dotnet test` shows the test app's output only when a test fails |
| 7 | Minor | `AccountsPostgreSqlTestGroup`'s summary did not mention the split | Updated; the file was added to the write set as shared |

**No material finding remains.**

Evidence, on `change/track-and-shorten-validation/b` from `main` at `730a7903`:
- **Bind loop (task 3.2).** Both orders reproduced three times out of three on Docker Desktop. With the default wildcard publish of port p, a later bind of `127.0.0.1:p` succeeded and its HTTP server answered the SSLRequest with `H`; a publish onto a port a `127.0.0.1` listener already held succeeded and the listener answered. With the port published on `127.0.0.1`, the forward bind failed with `EADDRINUSE` and the reverse publish failed with "ports are not available", which the guard retries. So the fixture binds to loopback. `pgbench` showed no throughput difference between the two publishes. A probe failure injected by hand produced one retry line, in `.tmp/validate/fixture-retries.log` as well as on standard error, and the collection passed.
- **Base (task 3.1).** Three gate runs on `730a7903` never started quiet (load 24.9, 6.4, and 17.5 after the 4-minute cap): 12m51s, 11m52s, and 11m14s; the third failed one test, `JobRecoveryPostgreSqlTests` case 19 ("worker-a did not check in"). Three slice B runs at load 8 to 11 took 15m51s, 15m12s, and 15m18s; classes without PostgreSQL slowed three to four times as much as the rest, which pointed at machine load. The owner asked to re-measure when quiet ("Re-measure when quiet").
- **Quiet re-measure (task 3.6).** Six full gates under one held validate lock, in on, off, off, on, on, off order, each waiting up to 10 minutes for a 1-minute load under 3: "on" is the slice as committed, "off" the same code without the orderer's assembly attribute.

  | Run | Orderer | Load At Start | Total | `dotnet` Lane | Integration |
  | --- | --- | --- | --- | --- | --- |
  | 1 | on | 2.85 | 9m10s | 8m24s | 8m19s |
  | 2 | off | 2.92 | 9m34s | 8m50s | 8m45s |
  | 3 | off | 4.09 | 10m09s | 9m23s | 9m18s |
  | 4 | on | 2.99 | 8m55s | 8m10s | 8m05s |
  | 5 | on | 5.96 | 9m10s | 8m24s | 8m19s |
  | 6 | off | 2.93 | 9m07s | 8m23s | 8m18s |

  Each run had 5,005 integration tests (the base's 4,999 plus the orderer's 6), 0 failures, no skips, the base's 6 explicit not-run tests per assembly, and no fixture retry. The median gain is 24 seconds (9m10s against 9m34s), with the orderer faster in two of the three pairs. By the owner's decision ("Land now, skip main runs"), the off runs stand in for the base: their 9m34s median matches the last quiet `main` measurement, 9m36s at `2483198a`. The gain is under Risks' 30 seconds, and the owner chose to land the slice.
- In the three quiet orderer runs, `operations-postgresql` started within the first 10 seconds, between the 2nd and 11th of about 52 collections; no `JobRecovery` or `JobLifecycle` flake occurred.
- `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, strict OpenSpec validation, and `git diff --check`: clean.

### Slice C (2026-12-04)

One independent general-purpose reviewer read the slice and ran the script tests (205 and 46, all passing) against Decisions 1, 9, 11 and 12; a second reviewer confirmed the fixes.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Material | `validate:history` summed the prefix's step times, so the overlapping `format` and `frontend:check` were counted twice | `concurrentSteps` tags both results with a `group`, the record keeps it, and `prefixSeconds` counts only each group's longest step |
| 2 | Minor | An interrupt during the concurrent group recorded neither step, even one that had finished | Each result is recorded as its step settles, then the group is put back in declared order |
| 3 | Minor | A SIGTERM to the gate left `dotnet format` and `frontend:check` running | `spawnLogged` tracks its children; the interrupt recorder stops them (`beforeExit`) after recording and before re-raising the signal |
| 4 | Minor | A stale copy of `runLane`'s doc comment sat on `spawnLogged`, and "never rejects" overstated it | Removed; the comment says it rejects only if the log cannot be created |
| 5 | Minor | The step-count arithmetic in a lane test still read `5 + 5 + 1 + 3` | `5 + 1 + 1 + 7` |
| 6 | Minor | The overlap test relied on a wall-clock bound, which a busy gate could break | Each child marks its start and waits for the other's mark; a both-fail case pins the "A and B" error |
| 7 | Minor | The not-run report test matched source text | `assemblyReportLine` is exported and tested for 0 and 2 not-run tests |

**No material finding remains.**

Evidence, on `change/track-and-shorten-validation/c` from `main` at `2753a0c8`. By the orchestrator's direction, the worker runs were taken as back-to-back pairs, and the prefix and EF gain is read from step times in the same runs, with no separate `main` runs:
- **Workers (task 4.3).** Six full gates under one held validate lock, each waiting up to 10 minutes for a 1-minute load under 3.

  | Run | Workers | Load At Start | Total | `dotnet` Lane | `frontend` Lane | `stack` Lane |
  | --- | --- | --- | --- | --- | --- | --- |
  | 1 | 4 | 14.52 (10-minute cap) | 9m41s | 8m48s | 5m30s | 3m12s |
  | 2 | 6 | 2.93 | 9m54s | 9m06s | 4m08s | 3m51s |
  | 3 | 6 | 2.92 | 9m17s | 8m45s | 3m51s | 3m35s |
  | 4 | 4 | 2.89 | 8m55s | 8m19s | 4m44s | 2m54s |
  | 5 | 4 | 2.89 | 9m08s | 8m34s | 4m48s | 3m07s |
  | 6 | 6 | 2.94 | 9m01s | 8m29s | 3m50s | 3m30s |

  Six workers shortened the `frontend` lane by about 55 seconds, but the `dotnet` lane sets the gate's length, and the six-worker gate was shorter in only one pair of three (medians 9m17s against 9m08s). Playwright stays on four workers. Every run passed: integration 5,047 tests with 5,041 passed and 6 not run (explicit), rules 1,716 with 1,710 passed and 6 not run, no Playwright retry, and no fixture retry.
- **Gain (Goals).** `format` plus `frontend:check` took a median 43.6 seconds in slice B's quiet runs and the merge run; the longer of the two took a median 31.2 seconds in these six runs; the EF checks took a median 3.0 seconds in slice B's `dotnet` lanes. The slice saves about 15 seconds (43.6 − 31.2 + 3.0 = 15.4) on the critical path. In these runs `format` took 30 to 34 seconds and `frontend:check` 24 to 28 beside it; the four EF checks took 7 to 10 seconds in the `stack` lane, which finished 5 to 6 minutes before the `dotnet` lane.
- The report now prints "6 not run (explicit)" for each assembly with explicit tests.

### Slice D (2026-12-04)

Slice D found no harness cause to fix, so it changes no code: every flake below is recorded and handed off. The evidence is the validate history (the 32 gate runs from 2026-12-03 16:27 to 2026-12-04 06:51 at the time of the diagnosis, each with its failed tests; a 33rd, at 07:11, is slice E's gate), the orchestrator's logs, and the shared session notes.

| Flake | Seen | Load At Start | Message | Diagnosis | Hand-Off |
| --- | --- | --- | --- | --- | --- |
| `accessibility-matrix.e2e.ts:904`, administrator product-access rows | Once, 2026-12-02 or 12-03 | Near 200 (recognition-lab jobs) | "browser-context teardown timeout" (the orchestrator's summary; the lane log was overwritten) | No failing log was retained, and there was no recurrence in 32 gates. Line 904 is the loop over every administrator row, so naming the product-access rows rests on that summary. A static read finds no lock or teardown defect: the product-access rows take no `withLock`, and their teardown is Playwright's context close plus the three automatic guards (`requestGuard` and `runtimeErrorGuard` only assert; `storageGuard` waits for `load`), all inside the 30-second test timeout. At a load near 200 on 14 cores, CPU starvation of the close or that wait is the likely cause. The risks the read finds: after a worker restart, `storedSession` signs in as the administrator inside the test's own 30 seconds, which a lock wait would have credited but a sign-in does not; and a teardown that times out gets only Playwright's fresh teardown slot | None until it recurs; the history now records the failing test and its message |
| `JobRecoveryPostgreSqlTests` case 19 | Once in the history, 2026-12-03 18:52 (the base, before the orderer) | 17.5 | `System.TimeoutException: worker-a did not check in.` | Cause not established. `WaitForFreshCheckinAsync` waits on real time, up to `OperationsHarness.RealTimeLimit` (90 seconds), for a check-in within a second of the fake clock, and the harness checks in every second, so worker-a went 90 seconds without one fresh check-in. Load 17.5 on 14 cores is a weak explanation for that; a stalled check-in loop, or check-ins stamped behind the fake clock after it advanced, fit as well | Operations' next change, with the cause to find first |
| `JobRecoveryPostgreSqlTests` case 20 | Not in the history | — | — | No failure was retained, so neither its message nor whether it timed out is known. It waits through `PumpUntilAsync` (shared with case 19) and `WaitWithoutAdvancingAsync`, both bounded by the 90-second `RealTimeLimit`, and `PumpForAsync`, a fixed loop | Operations' next change |
| `JobLifecyclePostgreSqlTests` case 17 | Once, during `index-rules-tests-by-number` (session note) | Not recorded | Got `executing`, expected `available`; passed 3 of 3 alone and on the rerun | Real-time job state under load | Operations' next change |
| `decks-journeys.e2e.ts:228` | Once, during `close-commander-playtest-gaps` (session note) | Not recorded | Not retained | Under load only; passed 12 of 12 alone, and no recurrence in 32 gates | Decks' next change |
| `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAtOrBeforeTheCaptureIsNotReported(refreshHoursAgo: -3)` | Twice: 2026-12-03 18:39 and 2026-12-04 06:42 | 8.8 and 3.4 | `Assert.False() Failure` on `pricesChangedSinceCapture` | Not load: the test reads `host.Clock.NowSeconds`, the real clock cut to whole seconds, once for the capture and again, after the seed, for the refresh. When a second boundary falls between the reads, the "same second" row (-3 hours) has its refresh one second after the capture, and the dashboard rightly reports a change. The fix reads the clock once | Analytics' next change, or a direct fix if the owner chooses |

- **`operations-postgresql`'s weight stays at 270.** Its flakes did not rise with the orderer: no Operations test failed in any of the 23 gates in the history after the base run that failed case 19, at least 15 of them with the orderer. (The 19:28 run on `e2ab11f9` records 20 of its failed tests, all Analytics, so it cannot rule an Operations failure in or out.)
- **The fixture flake** that slice B fixed (`PostgreSqlFixture` threw in `InitializeAsync`) appears once in the history, at 2026-12-03 19:28 on `e2ab11f9`, a commit without the guard, at load 47.6. It has not recurred since the guard landed.
- No harness fix, so slice D needs no gate runs of its own (Decision 12). `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, strict OpenSpec validation, and `git diff --check` are clean.

One independent general-purpose reviewer checked every claim against the history, the code, and the session notes.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Material | Case 19's "under load the worker missed it" is unsupported: the harness checks in every second and the wait gives up after 90, which load 17.5 hardly explains | The row says the cause is not established and names the other candidates; the hand-off asks Operations to find it first |
| 2 | Minor | Case 20 does not use case 19's wait | The row names its own waits and says its failure is unknown |
| 3 | Minor | Line 904 is the loop over every administrator row; `storedSession`'s sign-in after a worker restart draws on the test's budget | The row says the product-access rows come from the summary and names the sign-in risk |
| 4 | Minor | The history gained a 33rd run after the diagnosis | Named as slice E's gate |
| 5 | Minor | The dashboard test signs in before both clock reads | "after the seed" |
| 6 | Minor | Task 5.3 was ticked before this record existed | This record; committed with it |

**No material finding remains.**

### Slice E (2026-12-04): Build

One independent general-purpose reviewer read the workflow, the shard check, and the docs against Decision 13 and tasks 6.1 to 6.4, including the two artifact actions' source at their pinned tags.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Minor | `download-artifact@v8.0.2` puts a lone matching artifact straight into `path`, so with only one shard uploaded the report glob matched nothing and the check failed with a bare `ENOENT` | The check step names all five reports, and the script reports which file it cannot read |
| 2 | Minor | The Delivery Gates text said every `dotnet test` step sets `--max-threads`, but the listing step runs no tests | "every step that runs tests" |
| 3 | Minor | Only a local run shows that `--list-tests json` prints pure JSON | Watched for in task 6.5's first run |
| 4 | Minor | The `name` attribute is read from the first ` name="` in the element | Not changed: xUnit writes `name` second, after `id` |
| 5 | Minor | Decision 13's per-shard counts predate today's tree | Today's counts below; task 6.5 records CI's |
| 6 | Minor | Six jobs share one NuGet cache key, so a miss logs "cache already being saved" warnings | Not changed: harmless (since superseded: only `backend` saves it, per "Caches that save") |

**No material finding remains.**

Local evidence, on `change/track-and-shorten-validation/e` from `main` at `62141ed2`:
- With the workflow's filters, `--list-tests json` lists 705, 1,679, 573, 1,158, and 932 tests in shards 1 to 5: 5,047 in all, the unfiltered listing's count. Keyed by display name cut at the first `(`, the five listings equal the unfiltered one and no key is in two shards; uncut, they differ, because GUID theory rows get fresh arguments per discovery.
- `--max-threads 2` is accepted (the report reads "parallel (2 threads)"), and `--results-directory D --report-xunit --report-xunit-filename xunit.xml` with `--project` writes `D/xunit.xml`. Explicit tests appear in both the listing and the report (as `NotRun`).
- The check passes on the unfiltered listing against slice C's full gate report, and fails when that report is passed twice. `pnpm run test:scripts` passes, with the check's 12 tests.
- Tasks 6.5 to 6.7 need CI runs, which need the owner's approval through the orchestrator. The last run of the unchanged workflow, on `main` at `c129e128` (run 47191818197), took 30m16s: `backend` was cancelled at its 30-minute timeout during the tests, and `browser` failed in 21 seconds installing Chromium.

### Slice E (2026-12-04): CI Runs

The owner approved pushing `main` and the slice ("Yes, push both", relayed by the orchestrator); pull request 3 runs the slice. Both runs started at 12:16 UTC on the same base, `f21d5a80`.

| Run | Workflow | Image | Wall | Runner-Minutes | Outcome |
| --- | --- | --- | --- | --- | --- |
| 47332698564 (push, `main` at `f21d5a80`) | Unchanged | `ubuntu-latest`, now 26.04 | 30m15s | 39.6, with the tests unfinished | `backend` cancelled at its 30-minute timeout after 23 minutes of `dotnet test --solution` (format 3m58s, build 2m45s); `browser` failed in 19 seconds installing Chromium; image, frontend, and governance passed |
| 47332719571 (pull request, `c9d94498` = `f21d5a80` plus the slice) | Slice E | `ubuntu-24.04`, `nproc=2`, 7.6 to 7.7 GiB in every job | 19m03s | 89.5 | Every job inside its timeout; 5 test failures, below |

Slice E's jobs: `backend` 8m37s (build 2m01s; rules 1,716 and server 445 tests passed); integration shards 8m56s, 12m23s, 12m10s, 10m49s, and 9m58s (705, 1,679, 573, 1,158, and 932 tests; each build 1m30s to 2m33s); `integration-shards` 9s, "5 shards ran 5047 tests under 2339 names, matching the listing"; frontend 2m27s; image 4m20s; governance 39s; `browser` 19m03s (2m10s to stage the release and start the stack, then 874 tests in 16m10s on two workers; 871 passed). The browser job set the run's length, which is why it now runs in four shards (Decision 13, task 6.9).

The five failures are product or test defects on Linux that the old workflow never reached, not slice faults; each is handed off with its diagnosis:

- **`SpaHostingTests`, 2 rows (shard 4): `/Index.html` and `/INDEX.HTML` answer `503`.** Linux's static files are case-sensitive, so neither name matches `index.html`; the `{*path:nonfile}` fallback skips a path with an extension; the request falls to authorization, and with the database unreachable (`GrimoireWebApplicationFactory.Unreachable`) the closed identity gate answers `503`. macOS passes because its filesystem is case-insensitive. The production container is Linux and behaves like CI, and no spec requires case-insensitive shell names. Hand-off to the owner of SPA hosting: make `src/backend/Grimoire.Server/Http/SpaHosting.cs` serve those names, or drop the two rows.
- **`playtest-accessibility.e2e.ts:222`, light, dark, and stored light on a dark system, at 390 px: "document wider than the viewport", 413 against 390,** in the step "an action with each choice kind". The likely cause, not proven: the `Target permanent` select, whose longest option is "Grizzly Bears, controlled by Seat 1 (p1)", takes its width from that option, and Linux's fonts set it wider than macOS's, where the test passes. Hand-off to Playtesting's next change: keep the choice controls within their container (for example `max-width: 100%` on the select), and confirm on Linux.

Task 6.5's "no failures" waits on those hand-offs; its other evidence is above. The next run on the pull request measures the narrowed builds, the cache saves (task 6.8), and the browser shards (task 6.9).

### Slice E (2026-12-04): Implementation Review

One independent general-purpose reviewer read the slice's workflow, shard check, and docs, on the branch with `main` merged at `ae2e033b`, against Decision 13 and tasks 6.1 to 6.4, 6.8, and 6.9, and cross-checked run 47351137613. It ran the shard check's 12 tests and `stack.test.mjs`'s 206, which pin `ci.yml`; all passed.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Minor | The Playwright version guard `test -n "$version" && test -n "$ImageOS"` does not stop the step under `bash -e`, and without `pipefail` a failing `playwright --version` gives an empty version, so the cache key could lose its version and later go stale without an error | `set -o pipefail` and one `test` per line |
| 2 | Minor | The Delivery Gates text said every step that runs tests sets `--max-threads`, but only the `dotnet test` steps do | "every `dotnet test` step" |

Verified with no defect: every job on `ubuntu-24.04` with the `nproc` step first; `backend` builds only the two test projects it runs and keeps the OpenAPI drift gate; every project still compiles in some job; shard 5 is the complement, so a new namespace is never dropped; each shard uploads its report with `if: always()` and the check job runs on `!cancelled()`; each cache saves from one job only and only after a complete restore or install; the timeouts cover the observed jobs.

Gate: `pnpm validate` passed on `ae2e033b`, the slice with current `main` merged, in 19m29s with 0 failures; the run started at load 15.6 on 14 CPUs, so it is not compared with the baseline. After the two fixes, `pnpm run test:scripts` passed 556 of 556, and `check:openspec`, `check:docs`, `check:naming`, and `check:write-set` passed.

**No material finding remains.**

### Slice E (2026-12-04): CI Evidence

The repository went public on 2026-12-04, and its standard Linux runners grew from 2 vCPUs and 7.6 GiB to 4 vCPUs and 15 GiB. Each comparison below therefore pairs runs on the same runner size.

| Run | Workflow | Runner | Wall | Outcome |
| --- | --- | --- | --- | --- |
| 47332698564 (`main` at `f21d5a80`) | Unchanged | `ubuntu-latest` (26.04), 2 vCPU | 30m15s | `backend` cancelled at its 30-minute timeout with the tests unfinished; `browser` failed in 19 seconds installing Chromium |
| 47337617461 (pull request 3, `602c92c0`) | Slice E | `ubuntu-24.04`, `nproc=2`, 7.6 to 7.7 GiB | 13m50s | Every job inside its timeout; 5 Linux-only failures, since fixed by `fix-linux-ci-test-failures` (task 6.6) |
| 47417689509 (`main` at `2c2223e6`) | Unchanged | `ubuntu-latest` (26.04), 4 vCPU | 30m18s | `backend` cancelled at its 30-minute timeout after 26 minutes of tests (format 2m15s, build 1m33s); `browser` failed in 19 seconds: Playwright 1.58.2 does not support Ubuntu 26.04 |
| 47351137613 (pull request 3, `524a7dfe`) | Slice E | `ubuntu-24.04`, `nproc=4`, 15 GiB in every job | 8m44s | Green: every job passed, about 66.6 runner-minutes |

On 2-vCPU runners the slice took CI from at least 30 minutes to 13m50s; on 4-vCPU runners, from at least 30 minutes to 8m44s. Run 47417689509 is on a later `main` than the slice's base, but it is the unchanged workflow on the same runner size, and both of its failures are ones the slice removes.

Run 47351137613's jobs (task 6.5): every job printed `nproc=4 memory=15Gi`.
- `backend` 5m40s: build 56s, rules 1,710 tests in 2m15s, server 445 in 10s.
- Integration shards: 8m22s, 5m33s, 6m10s, 6m06s, and 7m22s, with 705, 1,673, 573, 1,158, and 932 tests passed, and their test steps 6m39s, 4m01s, 4m41s, 4m30s, and 5m52s. No shard's tests come near the 20-minute line, so the split stands.
- `integration-shards` 17s: "5 shards ran 5047 tests under 2340 names, matching the listing", so no test is lost or run twice.
- Frontend 2m11s (1,419 unit tests); image 1m52s; governance 33s.

Builds and caches (task 6.8): each job builds only what it runs.
- **Build Release:** 58s to 1m15s per shard, and 56s in `backend` with the OpenAPI drift gate, on 4 vCPUs. On 2 vCPUs the shards took 1m32s to 2m15s and `backend` 1m08s (run 47337617461), against 2m01s for `backend`'s whole-solution build in run 47332719571.
- **NuGet:** saved by `backend` in run 47332719571, then restored by every job in runs 47337617461 and 47351137613.
- **pnpm store:** saved by `frontend` in run 47337617461 ("Cache saved with key: pnpm-store-Linux-ed47e557…") and restored by every job using it in run 47351137613.
- **Playwright browsers:** saved by browser shard 1 in run 47337617461 ("Cache saved with key: playwright-Linux-ubuntu24-1.58.2") and restored by all four shards in run 47351137613, where installing Chromium's OS packages took 11 to 16 seconds.
- With every key unchanged, run 47351137613's save steps skipped as designed.

Browser shards (task 6.9): 5m24s, 4m53s, 5m59s, and 6m12s, with 219, 218 plus 1 skipped, 218, and 218 tests: 874 in all, the whole listing. Their Playwright steps took 4m41s to 5m33s. The accessibility-matrix shards no longer set the run's length, which is now set by integration shard 1.

What CI inherits from slices A to D (task 7.2): the longest-first collection order, through the integration assembly's attribute, and the Playwright JSON report, written by `playwright.config.ts`. Nothing else changes: the history file, the warning, and the gate's lanes are local only.

### Acceptance (2026-12-18)

Task 7.1, on `main` at `32044542`, each run holding the validate-profile lock after waiting for a 1-minute load under 3 (4-minute cap), and counted only when it started at or under the normal-load line of 4.9 (Decision 2):

| Run | Start load | Wall time | `dotnet` lane | `frontend` lane | `stack` lane | Counted |
| --- | --- | --- | --- | --- | --- | --- |
| 15:12Z | 2.49 | 9m42s | 8m46s | 6m24s | 2m51s | Passed, then the next run failed, so the count restarted |
| 15:25Z | 2.88 | 9m31s | 8m54s, failed | 6m18s | 2m40s | Failed: `WebStartedBeforeMigrateUsesCitextOnceTheGateOpensWithoutARestart` (Recent Flakes) |
| 15:39Z | 4.46 | 10m10s | 9m32s | 6m44s | 3m03s | 1 |
| 15:53Z | 5.18 | 9m56s | 9m19s | 6m36s | 2m59s | Not normal load; repeated |
| 16:07Z | 3.82 | 9m59s | 9m21s | 6m36s | 3m01s | 2 |
| 16:21Z | 4.50 | 9m07s | 8m32s | 6m11s | 2m41s | 3 |

The load never fell under 3 before a counted run, so each started when the 4-minute cap ran out. Each counted run had `main`'s totals: 1,716 rules tests, 5,880 integration tests, and 461 server tests (8,045 passed, 12 explicit not run, 0 failed, 0 skipped), and Playwright's 1,005 passed and 13 skipped (unchanged since 2026-12-06) with 0 retries and 0 flaky; the frontend and stack lanes passed. `pnpm validate:history` after the third: "Latest run (2026-12-18 16:21Z grimoire 32044542 passed): no regressions against the baseline." It lists the readiness test above as flaky (failed, then passed on the same clean commit).

Estimated saving (Goals): slice B's median gain of 24 seconds (Slice B) plus slice C's about 15 seconds (Slice C), about 39 seconds on the critical path. The gate now runs about 9m07s to 10m10s on a suite of 5,880 integration tests, against 9m36s on 2026-12-03 with 4,999. The approved target of about a minute off (about 8m30s, task 1.3) was not reached; the larger lever left is cloning a migrated template database, which `clone-migrated-test-databases` takes up (Decision 9, option 7).

### Whole Change (2026-12-18)

Independent reviewer, task 7.3, on `ff806e5f`: no material findings. The MODIFIED "Compact Validation Gate" matches the code on `main` clause by clause and keeps the main requirement's text apart from its stated changes (a scratch archive synced it as written); 17 ticked tasks checked true; the acceptance evidence agrees with the run logs and `validate:history`; the docs match; the change's 22 commits are unsigned with no attribution. Minor (7), fixed in the archive commit: stale status lines in `tasks.md` and `proposal.md` and a missing period; acceptance did not say the minute target was missed, nor give the browser totals and the load waits; two table cells were blank or loose; the new flake row read as observed and named no owner; the archive's trailing blank line. Left as written: the CI-split rule names test assemblies only, so the four browser shards rely on Playwright's own split with no exactly-once check (Decision 13). No further material findings.
