Status: drafted 2026-12-03; plan review closed after nine rounds (design, Plan Review Evidence). The Repository Owner approves next. No task below has started.

Rules for every slice:
- Write sets are in design Decision 10 and `write-set.json` (phase `planned`).
- Measuring runs hold the validate-profile lock and start at a 1-minute load under 3, with a 4-minute cap after which the run starts anyway and its load is recorded.
- Never touch the `grimoire-app` Compose project. Change no production code, test body, or assertion.
- Before each slice commit, run `pnpm validate` and `pnpm check:naming`. Commit the slice's code, evidence, and ticked tasks together, unsigned.

## 1. Plan Approval (Orchestrator)

- [ ] 1.1 Run `pnpm exec openspec validate track-and-shorten-validation --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Complete independent plan review until no material feedback remains, recorded in the design's Plan Review Evidence
- [ ] 1.3 The Repository Owner approves the plan through the orchestrator; record the date and any choice the owner made (slice order, the deferred template-clone change)
- [ ] 1.4 The orchestrator claims slice A's files with `pnpm change:claim` after `adopt-independent-change-conventions` has narrowed its claim on `scripts/stack/stack.test.mjs` (design Decision 10). If the owner wants slice B beside slice A, the first claim covers slice B's files only (the `Harness/**` and `Accounts/` paths and `PostgreSqlFixture.cs`) and slice A's are claimed once that narrowing lands

## 2. Slice A: Timing History, Report, And Warning

- [ ] 2.1 Add `scripts/stack/validate-history.mjs`: the record builder (design Decision 1), the normal-load rule, baseline, and regression functions (Decision 2), the summary warning lines (Decision 3), the report and its options including `--collection-weights` (Decision 4), and the Playwright report parser (Decision 5); and `scripts/stack/validate-history.test.mjs` with the cases design Decision 12 lists for slice A
- [ ] 2.2 In `validate()`: read git facts and the load at start, sample the load every 15 seconds, delete `.tmp/e2e/results.json` before the lanes, set the outcome by a flag at the end of the `try`, and in the `finally` block print the warning lines and append the record under the lock, so that a failed read or write prints one note and keeps the exit code; install `installInterruptRecorder` so SIGINT and SIGTERM append an `interrupted` record, remove the handlers, and re-raise the signal without releasing the lock, with one record per run and the handlers removed in `finally`; carry a child's signal on `run()`'s error and store it in `timedStep`'s and `runLane`'s result entries, so the `finally` block records `interrupted` for a step or lane ended by SIGINT or SIGTERM (Decision 1). Update the source-shape tests in `scripts/stack/stack.test.mjs`
- [ ] 2.3 Add the JSON reporter to `src/frontend/playwright.config.ts` (Decision 5)
- [ ] 2.4 Add `validate:history` to the root `package.json`, and add `validate-history.test.mjs` to `test:scripts` unless the pattern from `adopt-independent-change-conventions` task 5.4 already selects it
- [ ] 2.5 Document the history file, the report, the warning, and the normal-load rule in the validation section of `docs/development/development.md`
- [ ] 2.6 Evidence: `pnpm run test:scripts` passes, including the injected-writer failure case; two gate runs append two records; the second prints no warning; `pnpm validate:history` shows both
- [ ] 2.7 Independent implementation review until no material findings remain; record it in the design. Commit the slice

## 3. Slice B: The Fixture Guard, Longest-First Collections, And The External Sign-In Split

- [ ] 3.1 After slice A has merged, merge `main`, then run three quiet-machine gates to take the base: per-assembly totals, collection times, and the median wall time (design Decision 10 and Goals)
- [ ] 3.2 Run the bind loop for both orders of design Decision 8 and record the result. Add the start-and-probe guard to `PostgreSqlFixture` (up to three container starts, each retry written to standard error), and bind the published port to `127.0.0.1` through `WithCreateParameterModifier` only if the forward order reproduced
- [ ] 3.3 Add `tests/Grimoire.Server.IntegrationTests/Harness/LongestFirstCollectionOrderer.cs`, its assembly attribute in `Harness/AssemblyAttributes.cs`, and `CollectionWeights.cs` covering every integration collection of 10 seconds or more, seeded from gate-shaped runs only (task 3.1's three and this proposal's 13:17 and 14:25 runs), with the split seeded at about 370 and 460 (Decision 6)
- [ ] 3.4 Add `Accounts/AccountsExternalPostgreSqlTestGroup.cs` and change only the `[Collection]` attribute of `AccountExternalSignInPostgreSqlTests` (Decision 7)
- [ ] 3.5 Add unit tests for the orderer in `Harness/LongestFirstCollectionOrdererTests.cs`: the key rule for fixture and per-class names; weighted collections first, largest first; unweighted ones after, in ordinal order; the same input order gives the same output
- [ ] 3.6 Evidence: three quiet-machine gate runs (Decision 12, slice B), each with the base's per-assembly totals plus task 3.5's tests, zero failures, no new skips, and `retries: 0`; record the totals, the lanes, the last three collections to finish, the actual start order, where `operations-postgresql` ran, and any fixture retry. Report the median gain against task 3.1's base median; if it is under 30 seconds, stop for the owner (design Risks)
- [ ] 3.7 Independent implementation review until no material findings remain; record it. Commit the slice

## 4. Slice C: Gate Scheduling Trims

- [ ] 4.1 Move the four EF pending-model checks from the `dotnet` lane to the `stack` lane, after `test:scripts` and before the image build; update the source-shape tests that pin the lanes
- [ ] 4.2 Run `dotnet format --verify-no-changes` and `frontend:check` concurrently in the prefix, each with its own log under `.tmp/validate/`, each kept as its own step with its own time in the summary and the record, failing the prefix if either fails and naming which; the Release build and `release:prepare` stay after both
- [ ] 4.3 Run three quiet-machine gate runs on four Playwright workers and three on six; keep six only if all three six-worker runs are shorter and none flakes (Decision 12, slice C). Record the choice, and report the slice's median gain on the chosen worker count against three runs on the `main` it merged
- [ ] 4.4 Update the validation section of `docs/development/development.md` for the prefix and the lanes
- [ ] 4.5 Independent implementation review until no material findings remain; record it. Commit the slice

## 5. Slice D: Harness Flakes

- [ ] 5.1 Diagnose the `accessibility-matrix.e2e.ts:904` teardown timeout from its failing log or the history. Fix it if the cause is the lock helper or teardown; otherwise record the diagnosis and hand it off
- [ ] 5.2 For `JobRecoveryPostgreSqlTests` cases 19 and 20, `JobLifecyclePostgreSqlTests` case 17, and `decks-journeys.e2e.ts:228`: record each failure's message and load from the history's failed-test entries and the orchestrator's logs. Lower `operations-postgresql`'s weight if its flakes rose in slice B's runs, and hand each test-body fix to its feature's next change with the diagnosis
- [ ] 5.3 Independent implementation review until no material findings remain; record it. Commit the slice

## 6. Closeout

- [ ] 6.1 Acceptance: three consecutive quiet-machine gate runs on `main`, each classified as normal load, with that `main`'s totals, zero failures, and no new skips; `pnpm validate:history` shows no regression. Record the history lines, and slices B and C's measured gains and their sum as the estimated saving, in the design
- [ ] 6.2 Record CI as not run (nothing is pushed) and list what CI inherits (the collection order and the Playwright JSON report)
- [ ] 6.3 Independent implementation and evidence review of the whole change until no material findings remain; record it
- [ ] 6.4 Archive with normal spec sync after strict validation; commit the archive move and the main-spec change together
