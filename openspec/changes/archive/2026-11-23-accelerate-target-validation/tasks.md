## 1. Plan Approval

- [x] 1.1 Strictly validate the proposal, design, `delivery-and-operability` delta, and task graph: `pnpm exec openspec validate accelerate-target-validation --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`. Confirm the delta modifies only "Compact Target Validation Gate", archive mode is normal sync, no Phoenix file or production code is planned, and nothing starts the target Compose project before task 6.1.
- [x] 1.2 Complete independent plan review until no material feedback remains, and record each round in the design's Plan Review Evidence.
- [x] 1.3 Record the baseline (design Decision 7): the serial non-Compose steps with per-step times, the xUnit per-assembly totals and per-collection times, and the Playwright totals.
- [x] 1.4 Record the orchestrator's exclusive edit window for the shared files and the base ref each slice rebases onto (design Decision 8). Commit the approved plan with the baseline.

  Evidence (2026-11-23): strict validation, `check:openspec`, `check:docs`, and `git diff --check` pass. Plan review closed at Round 3 with no further material feedback (design, Plan Review Evidence). The baseline is in the design's Verification Evidence. The orchestrator assigned the edit window and the `refs/heads/main` base ref (design Decision 8).

## 2. Slice 1: Timings And Concurrent Lanes

- [x] 2.1 Add per-step timing, the closing summary, the emptied output directory, the `dotnet test` report options with the fixed file name and per-module layout, the missing-report check, and `summarizeXunitReports` (design Decision 1), with `stack.test.mjs` tests for the parser and the duration formatting.
- [x] 2.2 Add the serial prefix with `release:prepare`, the internal `validate-lane <name>` subcommand (accepted by `parseArguments` and `main`, with a `stack.test.mjs` test), the three lanes with one log and one results file each, the failure report, and the any-lane exit code decided by each child's exit code and signal, with a missing results file reported as a failure (design Decision 2). Keep the containers-present refusal and the reset guards ahead of the lanes, and repeat them in the `stack` lane. Update the source-shape tests in `stack.test.mjs` so they still prove that `verify` gates the restart gates, the stack stops afterwards, and the four EF contexts are checked.
- [x] 2.3 Update `docs/development/target-development.md` (Validation): the prefix, the lanes, the log directory, and how to read a failed lane.
- [x] 2.4 Evidence: `pnpm run test:target-scripts` passes; the `dotnet` and `frontend` lane commands run concurrently at least twice with the baseline totals and no failures; record their times.
- [x] 2.5 Independent implementation review of the slice until no material findings remain; record it in the design's Implementation Review Evidence. Commit the slice.

  Evidence (2026-11-23): `node --test scripts/target/stack.test.mjs` passes 136 tests. Two runs of the prefix, then the `dotnet` and `frontend` lanes concurrently, both passed with the baseline totals and no new skips. The integration tests had 2,334 tests (2,331 passed, 3 skipped), the unit tests 379 passed, and Playwright 547 passed with 1 skipped. Times are in the design's Verification Evidence. The implementation review found nothing material, and its five minor findings were fixed (design, Implementation Review Evidence). Following the orchestrator's naming direction, the output directory is `.tmp/validate/` and the Compose step is labelled "compose stack".

## 3. Slice 2: Parallel PostgreSQL Collections

- [x] 3.1 Confirm from a running fixture container's command that Testcontainers already applies `fsync=off`, `synchronous_commit=off`, and `full_page_writes=off` to the integration-test containers, and record it (design Decision 3). The fixtures do not change.
- [x] 3.2 Drop `DisableParallelization` from the six collection definitions and split `persistence-postgresql` into the four feature collections (design Decision 4), changing only `[Collection]` attributes and collection definitions. Before the runs, list every class that asserts on wall-clock time or touches process-wide state (environment variables, static fields, the current directory, fixed file paths).
- [x] 3.3 Evidence: three integration-test runs with the xUnit report, each with the baseline per-assembly totals, zero failures, and no new skips; record per-collection times and where the real-clock classes ended up.
- [x] 3.4 Independent implementation review of the slice until no material findings remain; record it. Commit the slice.

## 4. Slice 3: Playwright Workers And Concurrent Server Start

- [x] 4.1 Audit every e2e spec for state shared across workers or projects (known accounts, singleton jobs, rate limits, mail preview capacity, order inside a file), and record the hazards and their fixes in the design. Name every per-client limit the suite can reach (access requests, mails per email, password sessions, external starts, approval previews, token requests) with its peak use.
- [x] 4.2 Raise `AccessRequestsPerMinute` and `AccessRequestMailsPerEmail` on every server except `rate-limited`; add the cross-worker lock helper, lock `signInAsKnownUser` per server and address, and lock each audited shared-state group; set the worker counts (local, CI, external mode) and parallel mode for the accessibility matrix; lock the `admin-jobs` group, with the wait added to the test timeout; add the durability flags to the e2e container (design Decisions 3 and 5). Any spec other than `admin.e2e.ts` and `accessibility-matrix.e2e.ts` needs a recorded window extension first.
- [x] 4.3 Start the seven servers concurrently after the cluster SQL (design Decision 6).
- [x] 4.4 Evidence: three browser-suite runs with the baseline totals, no failures, and `retries: 0`; record the times, the final worker count, and the server start time. Run the suite once more with `CI=1` to exercise the two-worker path.
- [x] 4.5 Combined-load evidence: run the `dotnet` and `frontend` lanes and the image build (`accel-measure` tag) concurrently three times with the baseline totals, zero failures, and no new skips; choose the final local worker count from them.
  Moved after slice 4: two attempts ran out of ephemeral ports in the `dotnet` lane (design, "Combined Load Blocked by Port Exhaustion").
  Evidence (2026-11-23): after slice 4, three runs passed with the baseline totals (.NET 3,087 passed, 3 skipped; Playwright 547 passed, 1 skipped), no port errors, and a peak TIME_WAIT of at most 1,704; an earlier set found one URL race in `accounts.e2e.ts`, now fixed. Playwright stays on four local workers (design, "Combined Load After Pooling").
- [x] 4.6 Independent implementation review of the slice until no material findings remain; record it. Commit the slice.

## 5. Slice 4: Pooled Test Connections

- [x] 5.1 Plan review of design Decision 9 and these tasks until no material findings remain; record it.
- [x] 5.2 Pool the fixture's connections (design Decision 9): in `PostgreSqlFixture.cs`, pool the strings with a per-reset `Application Name` and a 30-second idle lifetime, record every built string, and clear the recorded pools before a reset or restore drops a database; in `TargetServices.MigrateAsync`, clear all pools before an opt-in run, which `TargetDatabaseGuardPostgreSqlTests` and `CrossRuntimeRejectionPostgreSqlTests` need; in `CrossRuntimeArtifacts.WaitForIdleAsync`, clear all pools before each poll and update the comment that relied on `Pooling=false`; in `TargetWebReadinessPostgreSqlTests`, keep the migration-lock holder unpooled; in `CollectionCatalogReplacementPostgreSqlTests`, clear the fixture's pools after changing the web role's `deadlock_timeout`.
- [x] 5.3 Evidence: measure the integration totals on the slice's base, then three runs with those totals, zero failures, and no new skips, each sampling TIME_WAIT and the highest client-backend count per container once a second; record the peaks against the 13,107 baseline and the 100-connection limit, the times, and any further test that needed a change.
- [x] 5.4 Independent implementation review of the slice until no material findings remain; record it. Commit the slice.

## 6. Whole-Gate Evidence And Archive

- [x] 6.1 With the Repository Owner's go-ahead, and while the orchestrator is not using the target Compose project, run `pnpm target:validate` once and record each step's and lane's time against the baseline.
  Evidence (2026-11-23): the orchestrator's run on main `16c7a55`, which contains every slice, passed in 4m59s against a baseline of about 23m40s without Compose; the design's "Whole Gate" section has each step and lane.
- [x] 6.2 Record CI as not run, with the reason (nothing in this program is pushed; the remote has had no runs since 2026-03-26), and confirm acceptance rests on the local evidence of tasks 1.3, 2.4, 3.3, 4.4, 4.5, 5.3, and 6.1.
  Evidence (2026-11-23): CI not run; see the design's "CI" section.
- [x] 6.3 Independent implementation and evidence review of the whole change until no material findings remain; record it.
- [x] 6.4 Archive with normal spec sync after strict validation; commit the archive move and the main-spec change together.
