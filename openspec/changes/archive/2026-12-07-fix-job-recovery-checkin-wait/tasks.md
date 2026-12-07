Status: drafted 12/7/2026; the fix and its regression test are built on `change/fix-job-recovery-checkin-wait/a` to prove the diagnosis. Plan review closed after three rounds; load rounds passed. Approved by the Repository Owner 12/7/2026; claimed; `pnpm validate` passed and implementation review closed 12/7/2026. Merged into `main` and archived with spec sync 12/7/2026.

Rules:
- One contributor builds the change on `change/fix-job-recovery-checkin-wait/a`, cut from `main` at `fd1f6cfb` before the claim; after the claim it merges `main`, and its `write-set.json` matches `main`'s.
- Tests run only in disposable databases (Testcontainers and `grimoire-validate`). Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-job-recovery-checkin-wait --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (three rounds, closed 12/7/2026)
- [x] 1.3 After the owner approves the plan, land it on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim fix-job-recovery-checkin-wait`, and merge `main` into the branch. Approved 12/7/2026; landed as `f0510edd`, claimed as `c2ef1f38`, merged into the branch

## 2. Fix (review tier T1)

- [x] 2.1 `tests/Grimoire.Server.IntegrationTests/Operations/JobRecoveryPostgreSqlTests.cs`: `CheckinWaitHoldsWhenTheClockMovesDuringACheckin` per design Decision 2; it fails on `main`'s wait
- [x] 2.2 Same file: `WaitForFreshCheckinAsync` accepts a check-in from one second before the wait's start, and moves the fake clock one second after half a second stale, at most five times, logging each nudge, per Decision 1; the class passes

## 3. Evidence And Review

- [x] 3.1 Three rounds of the class under heavy CPU load (busy loops well past the core count), counting nudges from the test output; every round passes, and Case 19 needs at most a few nudges per wait. Record them in the design
- [x] 3.2 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on the branch; record them in the design
- [x] 3.3 Independent implementation review until no material findings remain, recorded in the design
- [x] 3.4 After the merge into `main`, archive with spec sync on `main`. Merged into `main` and archived 12/7/2026
