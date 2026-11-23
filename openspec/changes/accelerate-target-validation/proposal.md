## Why

`pnpm target:validate` takes about 23 minutes and runs many times in every migration slice. A read-only analysis on 2026-11-23 found where the time goes: integration tests take 15m36s (67%) because six PostgreSQL xUnit collections are marked `DisableParallelization = true` and run one after another, each resetting roles and the database and rerunning `migrate` per test; Playwright takes 6.0m on one worker; and every `validate()` step runs after the one before it, although most of them share no files or ports. The gate also prints no timings, so nobody can see which step got slower.

## What Changes

- **Measure.** `validate()` prints each step's elapsed time and a summary table, and passes `--report-xunit` to the .NET tests so the slowest xUnit collections, with test, failure, and skip counts, are printed after the test step.
- **Run independent lanes concurrently.** After a shared serial prefix (tool restore, format, Release build, `frontend:check`, and the release publish that browser tests use), three lanes run as separate processes, each with its own log:
  - `dotnet`: .NET tests, then the four EF Core pending-model checks;
  - `frontend`: Playwright against the release staged by the prefix;
  - `stack`: the stack-script tests, the image build, then the clean-volume Compose start, verify, restart gates, and stop.

  The gate fails when any lane fails, and it names the lane, its log, and the log's tail.
- **Make the browser-test PostgreSQL container non-durable.** The e2e container runs with `fsync=off`, `synchronous_commit=off`, and `full_page_writes=off`, as the integration-test containers already do: Testcontainers.PostgreSql 4.16.0 sets those three by default. These settings change only crash recovery, which no test exercises. The Compose `target-db` keeps its durable defaults.
- **Run the PostgreSQL collections in parallel.** The six collections drop `DisableParallelization`, and the 277-method Persistence collection splits by feature into four collections, each with its own container. A class that proves real-clock scheduling stays in a serial collection if repeated runs show it flakes under load.
- **Run Playwright on several workers.** The suite runs on four workers locally (two on CI's smaller runners, one in external mode), with the accessibility matrix in parallel mode. Every e2e server except `rate-limited` gets raised per-IP and per-email access-request limits (today only `accounts` and `providers` raise the per-IP limit, and no server raises the per-email cap), and tests that share one known account or one singleton job take a cross-worker lock instead of relying on one worker.
- **Start the seven e2e servers concurrently** after the shared cluster setup.
- **Pool the integration tests' database connections.** The PostgreSQL fixture stops disabling connection pooling, which opened a new TCP connection for every database call and used up to 13,107 of the Mac's 16,384 ephemeral ports. Each reset starts new pool keys and clears the pools of the strings the fixture built, so a connection string built or derived after a reset never reuses a connection the reset killed.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: the "Compact Target Validation Gate" requirement adds per-step timing, the xUnit collection report, concurrent lanes with one log each and any-lane failure, and the rule that harness speedups never drop, skip, or narrow a check.

## Impact

- **Scripts:** `scripts/target/stack.mjs` (`validate()`, a lane runner, report parsing) and `scripts/target/stack.test.mjs`.
- **.NET tests:** `tests/Grimoire.Server.IntegrationTests` collection definitions and the `[Collection]` attributes of the Persistence-collection classes, plus, for pooling, `Persistence/PostgreSqlFixture.cs`, `Persistence/TargetServices.cs`, `Persistence/TargetWebReadinessPostgreSqlTests.cs`, `Accounts/CrossRuntimeArtifacts.cs`, and `Collection/CollectionCatalogReplacementPostgreSqlTests.cs`. No production code changes.
- **Browser tests:** `src/frontend/playwright.config.ts`, `src/frontend/e2e/support/stack.ts`, `src/frontend/e2e/support/fixtures.ts`, and any spec whose shared state needs a lock or a serial describe.
- **Shared files:** `scripts/target/stack.mjs` and the e2e harness are shared files under the umbrella rule in `openspec/changes/modernize-grimoire-platform/design.md`. This change edits them only inside an exclusive edit window the orchestrator assigns and records (design Decision 8).
- **Documentation:** `docs/development/target-development.md` (Validation).
- **Unchanged:** the Phoenix code, CI's job layout, the Compose topology and its durable database, production configuration, and the set of tests and checks the gate runs.
- **Deferred:** cloning a template database instead of resetting and migrating per test (needs a proof that a clone equals a fresh `migrate`: schema dump, security snapshot, and marker). It is out of scope here.
