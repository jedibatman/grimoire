## Context

The operations harness runs Quartz 4.7.3 on a `FakeTimeProvider` with a one-second check-in interval. `ClusterManager.Run` computes its sleep from the fake clock (`interval - (now - lastSuccessfulCheckIn)`, or `ShortPause`, 100 milliseconds, when that is not positive) and sleeps with `Task.Delay(timeToSleep, timeProvider, token)`. `AdoJobStoreBase.ClusterCheckIn` calls `RecordCheckIn`, which reads `timeProvider.GetUtcNow()`, runs `UpdateSchedulerState`, then sets `LastCheckin` to the time it read; `ClusterManager.Manage` copies that into `lastSuccessfulCheckIn`.

`Case19AttemptOnAnotherCheckedInInstanceIsNotRescued` loops seven times: wait for worker-a's check-in to be within a second of the fake clock (`WaitForFreshCheckinAsync`, on `main` real time only), reconcile from web-1, then `clock.Advance(1 minute)`. If the advance lands while the loop is parked in `Task.Delay`, the delay fires and the loop checks in at the new time. If it lands anywhere from `RecordCheckIn`'s clock read until `Task.Delay` has registered its next fake-clock timer (through the write, the commit, and `ComputeTimeToSleep`), the stored check-in is a minute old, the loop's next sleep is `ShortPause` (or a timer due a minute late) on the fake clock, and nothing advances the fake clock again. Case 19's reconcile runs right in that gap. The loop can also park, on the fake clock, in the back-off after a failed check-in (Quartz's default `DbRetryInterval`, 15 seconds, once the retry window has closed). The wait then times out at `OperationsHarness.RealTimeLimit`, 90 seconds. A slow write, as under load, widens the window.

## Goals / Non-Goals

**Goals:** the check-in wait finishes whenever the worker can check in, however slowly its check-ins are written; a test that proves the race and the fix.

**Non-Goals:** changing Quartz, its configuration, or `OperationsHarness` (owned by `clone-migrated-test-databases`); other waits in the suite, which advance the clock themselves (`PumpUntilAsync`) or wait on things that do not sleep on the fake clock.

## Decisions

### Decision 1: Measure freshness from the wait's start, and nudge the fake clock a bounded number of times

The wait takes its floor once, when it begins: a check-in counts when it read the fake clock no earlier than one second before that time. While the check-in stays stale for 500 milliseconds of real time, the wait moves the fake clock one second, the harness's check-in interval, at most five times, polling every 50 milliseconds under the same 90 second ceiling. The wait reacts to a stale row, not to a known cause, so by repeating it wakes any fake-clock sleep of up to five seconds the loop can park in (`ShortPause`, or an interval timer due a minute late); it must not be narrowed to "a blocked write". A longer sleep, such as the 15 second back-off after a failed check-in, still fails at the ceiling, as on `main`.

Because any check-in after a nudge reads a time at or past the floor, it counts however long its write takes, so the wait converges whatever the check-in latency (plan review round 1 showed a floor that moves with each nudge can chase a slow check-in forever). Five nudges keep the fake clock within six seconds of an accepted check-in, inside the reconciler's liveness bound (`last + GREATEST(checkin_interval, now - the observer's own last check-in) + 7.5 seconds`, `JobReconciler`; web-1 has no row, so the bound is 8.5 seconds), so Case 19's observer still sees worker-a live; the extra seconds are far inside the five-minute stuck grace the case is about. A worker that cannot check in still fails at the ceiling, with the nudge count in the message. Each nudge is written to the test output, so load runs can count them.

Alternatives: a floor that follows the moving clock (round 1: livelocks when check-ins are slower than a nudge); advancing the clock on every poll (moves time in every run); waiting for the loop to be parked before each `Advance` (no observable hook in Quartz); real-time waiting alone (the loop sleeps on the fake clock).

### Decision 2: Prove it with a row lock

The regression test locks worker-a's `qrtz_scheduler_state` row from an admin connection, moves the clock a second so the loop wakes, reads the time, and blocks on its `UPDATE`, waits without advancing until `pg_stat_activity` shows a session in the test's database that the holder blocks (`pg_blocking_pids`), moves the clock a minute, and rolls the lock back. The locking statement also reads the row's check-in time. After the rollback the test waits, without advancing, for that time to change (only the blocked check-in writes the row next) and requires the new time to be no later than the pre-jump clock, which proves the jump landed inside the window, before the final wait. A check-in already in flight when the lock is taken blocks the same way with an earlier time, so the check does not need the loop to be parked (plan review round 2). With `main`'s wait it failed with `worker-a did not check in.` after 1 minute 31 seconds; with nudging disabled in the revised wait it fails the same way.

### Owner Decisions (12/7/2026)

The Repository Owner approved the plan with the recommended answers: at most five nudges per wait, keep the regression test, and put the requirement in `modern-dotnet-platform`.

## Risks / Trade-offs

- [The nudge moves time the test did not ask for] → It fires only after half a second stale, one second at a time, at most five times; Case 19's assertions are about minutes, and its liveness bound is 8.5 seconds.
- [The one-second step duplicates the harness's `CheckinInterval`] → The wait's comment names it; `OperationsHarness.cs` belongs to `clone-migrated-test-databases`, so this change does not share a constant with it.
- [A future Quartz version reads the clock after its write] → The wait still works, and the regression test's landed-time check fails, which shows the race is gone; then revisit the wait.

## Evidence

| Run | Result |
| --- | --- |
| First regression test (`0b58c226`) with `main`'s wait (12/7/2026) | Failed: `System.TimeoutException : worker-a did not check in.` after 1m 31s |
| `JobRecoveryPostgreSqlTests` class with the first fix, load about 3 (12/7/2026) | 20 of 20 passed in 58s |
| Class with the revised fix, load about 3 (12/7/2026) | 20 of 20 passed; one nudge, in the regression test, none in Case 19 |
| Regression test at `12b4f0c1` with nudging disabled (12/7/2026) | Failed: `worker-a did not check in after 0 nudge(s) of the clock.` after 1m 31s |
| Three rounds of the class under 42 busy loops on 14 cores, at `12b4f0c1` (same wait as the final code), 12/7/2026 | Load 45 to 225 (one-minute average). All three passed 20 of 20. Nudges: 1, 2, and 1 in total per round, each a single nudge in one wait |
| Class at `335b0b9f` (round-2 test fix), load 64 to 180 falling (12/7/2026) | 20 of 20 passed; one nudge |
| Final regression test at `d2b28f38` with nudging disabled (12/7/2026) | Failed: `worker-a did not check in after 0 nudge(s) of the clock.` after 1m 31s |
| `pnpm validate` at `d2b28f38`, load 12 to 39 at the start (12/7/2026) | Passed in 10m10s, every lane: backend 1,710, 5,050, and 445 passed, 0 failed; browser 965 passed, 13 skipped, 0 failed. `pnpm check:naming` no hits; `pnpm check:write-set` inside the declared set |

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/7/2026) | Independent general-purpose subagent | 2: a floor that follows the moving clock can livelock under slow check-ins; review tier T0 should be T1. Minor: the window and parked sleeps were described too narrowly; lock detection too broad and unproven; untestable second scenario; tidies; owner approval before the claim | Decision 1 rewritten (fixed floor, at most five nudges, nudge logging); tier T1; Context widened; test uses `pg_blocking_pids` and checks the pre-jump check-in; scenario dropped; class summary, duplicate summary and test reference fixed; task 1.3 gains the owner's approval; task 3.1 gains load rounds |
| Plan 2 (12/7/2026) | Same reviewer | 1: requiring the landed check-in to equal the pre-jump time fails when a check-in is in flight as the lock is taken. Minor: the wait cannot wake the 15 second failure back-off; the liveness formula was misquoted; a long comment line | The test reads the row's time with the lock and requires it to change to a time no later than the jump; the parked-sleep claims narrowed to five seconds; formula corrected; comment rewrapped |
| Plan 3 (12/7/2026) | Same reviewer | None. Minor: the future-Quartz risk overclaimed that the test passes; a sentence in Context was out of order | Both reworded. No further material findings |
| Implementation (12/7/2026) | Fresh general-purpose subagent, tier T1 | None. Minor: stale status line in tasks; failing runs did not name the test commit, and the final test had no recorded failing run | Status line updated; commits named in the Evidence; the final test run with nudging disabled and recorded. No further material findings |
