## Why

`pnpm validate` gates every merge and often runs several times per change, so its wall time sets how fast every change moves. The first iteration (`archive/2026-11-23-accelerate-target-validation`) cut it from about 24 minutes to 4m59s. It has crept back: runs on 2026-12-02 and 2026-12-03 took 9m41s to 19m14s. The owner, on 2026-12-03: "Full validation is creeping up again and that is the single quickest way to speed up iteration."

Two things are missing:

- **Memory.** The gate prints a step summary and an xUnit collection report, then forgets them. Nobody sees a slowdown arrive, and finding one takes a manual measuring pass like the one behind this proposal. The owner, 2026-12-03: "can we not just bake into the validation / test automation timing information so we dont have to check when we want to improve things?"
- **A shorter critical path.** A quiet-machine run on 2026-12-03 took 9m36s, and the .NET lane set that time at 8m51s. The lane's integration tests are limited by their total work. A trial that started the longest collections first saved only about 45 seconds, because the collections slowed each other (design, Orderer Trials).

**Status: drafted 2026-12-03; plan review closed after ten rounds, the tenth for the CI slice (design, Plan Review Evidence). The Repository Owner approved the plan 2026-12-03; slices A to E were built and merged 2026-12-03 and 2026-12-04, acceptance passed on `main` 2026-12-18, the whole-change review closed 2026-12-18, and the change is archived.**

## What Changes

Ranked by expected saving on a quiet machine. The design's Decision 9 has the evidence and the arithmetic.

1. **Timing history, report, and warning (first; enables measuring the rest).** Every `pnpm validate` run, passing or failing, appends one JSON line to a local, unversioned history file shared by every worktree. A new `pnpm validate:history` command shows recent runs, per-lane and per-step trends, and regressions against a rolling baseline of normal-load runs. The validate summary prints one warning line for each lane or step well above that baseline, and says when a run started under heavy load and so is not compared. Playwright writes a JSON report so the history holds its slowest specs and any retries or flaky tests.
2. **Start the longest xUnit collections first, and split the longest one.** xUnit v3 starts collections in a random order, so a long collection that starts late becomes a tail. An assembly-level collection orderer starts named fixture collections first, longest first, from a committed weight table. `AccountExternalSignInPostgreSqlTests` moves out of `accounts-postgresql` into its own collection with its own container. The same slice first guards the PostgreSQL test fixture against a flake that failed a collection in 2 of this proposal's 6 runs of the integration assembly (2 of the 4 integration-only runs), so its evidence runs can pass. Expected: about 45 seconds off the .NET lane, as measured in a trial.
3. **Gate scheduling trims.** Run the four EF pending-model checks in the `stack` lane instead of after the .NET tests; run `dotnet format` beside `frontend:check` in the prefix; run Playwright on six workers if the combined-load runs show the `frontend` lane on the critical path and stable. Expected: about 22 seconds, plus up to about a minute of `frontend` lane time when that lane would otherwise set the gate's length.
4. **Known flakes.** A retry costs a whole run (about 10 minutes), so each flake seen since 2026-12-01 gets a diagnosis. This change fixes the ones whose cause is the harness: ports, locks, scheduling, or a timeout the harness sets. It hands a flake whose fix would change a test assertion or production code to its feature's next change, with the diagnosis. The worst harness flake turned up in this proposal's own measuring runs: a test fixture's database connection reached an HTTP server on the same port. It is fixed first, in item 2's slice.
5. **CI sized for its runners.** The first iteration tuned the tests for this 14-core machine and never ran CI. The last CI run, on 2026-12-02, timed out after 30 minutes with the integration tests still running, and its browser job failed in seconds because `ubuntu-latest` moved to an Ubuntu that Playwright 1.58.2 does not support. This slice pins the runner image, runs one test assembly at a time, sets CI's test parallelism from each runner's measured cores, and splits the integration tests across five parallel jobs with a check that every test runs exactly once. Acceptance: CI's wall time before and after on its own base, no failures, and no lost tests. CI needs a push, which waits for the owner's approval.
6. **Deferred, with evidence: the path to about 7 minutes.** Cloning a migrated template database instead of running `migrate` per test (`migrate` is about a quarter of integration-test time; a clone could save up to about 18%) and cheaper per-test web hosts (about another quarter) are the next large levers. Together they are half of all integration-test time, and the trials show that only less work, not a better order, shortens the .NET lane much further. Each needs its own proof or profiling, so this change records the measurements and leaves them to a follow-up change. This change's target is about a minute off, about 8m30s on today's base. Each speed slice reports its measured gain against its own merge base, and their sum is reported as an estimate. Acceptance on `main` is no failures, no lost tests, and no regression against the run history.

No production code, test assertion, or skip changes, and no existing test is removed: the only new .NET tests are the collection orderer's own. A test may move to another collection, and harness code (fixtures, locks, ports, ordering) may change. CI's jobs change as item 5 says; the Compose topology does not.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: "Compact Validation Gate" adds the run history, the history report, the regression warning, the load reading, concurrency inside the prefix, and adds moving a test class into another collection without changing it, and replacing a disposable database container that failed to start or answer, to the list of allowed harness changes; and lets CI split a test assembly across parallel jobs only with a check that every test runs exactly once.

## Impact

- **Scripts:** `scripts/stack/stack.mjs` (record and warning in `validate()`, prefix and lane changes) and `scripts/stack/stack.test.mjs`; new `scripts/stack/validate-history.mjs` and `scripts/stack/validate-history.test.mjs`; root `package.json` (`validate:history`).
- **.NET tests:** a new collection orderer and weight table, and a new collection definition, in `tests/Grimoire.Server.IntegrationTests/Harness/`; one `[Collection]` attribute in `Accounts/AccountExternalSignInPostgreSqlTests.cs`; a start-and-probe guard in `Persistence/PostgreSqlFixture.cs`. No test body changes.
- **Browser tests:** `src/frontend/playwright.config.ts` (JSON reporter, possibly the worker count); a fix in a lock or teardown helper under `src/frontend/e2e/support/` only if the `accessibility-matrix.e2e.ts:904` flake's cause lies there.
- **CI:** `.github/workflows/ci.yml`; new `scripts/ci/check-integration-shards.mjs` and its tests.
- **Documentation:** the validation section of `docs/development/development.md`, and the Delivery Gates table in `docs/architecture.md`.
- **Coordination:** `adopt-independent-change-conventions` owns `scripts/stack/stack.test.mjs` and shares `scripts/stack/stack.mjs` and `package.json` while it builds. The slices that edit `stack.test.mjs` wait until it narrows its claim (design Decision 10).
- **Unchanged:** production code, the tests and their assertions, the Compose topology and its durable database, and the `grimoire-app` project.
