## Why

`JobRecoveryPostgreSqlTests.Case19AttemptOnAnotherCheckedInInstanceIsNotRescued` failed once in the `streamline-navigation-and-home` gate on 12/6/2026 with `worker-a did not check in`, after 90 seconds of real time, while other work loaded the machine. Its class then passed alone. The failure is a race between the test's fake clock and Quartz's check-in loop, not load alone:

- Quartz 4.7.3 reads the clock, then writes the check-in row, and records the time it read (`RecordCheckIn`, which `AdoJobStoreBase.ClusterCheckIn` calls). Its check-in loop sleeps on the same clock.
- The test waits, on real time only, for a check-in within a second of the fake clock, then moves the fake clock a minute.
- When the minute jump lands after a check-in has read the clock and before the loop has set up its next sleep, that check-in is stored a minute stale, and the loop parks on a fake-clock sleep (`ClusterManager.ShortPause`, 100 milliseconds) that nothing advances, so no fresh check-in ever comes. Load makes the write slower and the window wider.

A new test reproduces it every time by holding the check-in row locked across the jump: before the fix it fails with the same message after 90 seconds.

**Status: drafted 12/7/2026; plan review closed after three rounds (design, Review Record). The fix and its regression test are built on `change/fix-job-recovery-checkin-wait/a`. Approved by the Repository Owner 12/7/2026 (five nudges, keep the regression test, `modern-dotnet-platform`); built, validated, and reviewed; merged into `main` and archived with spec sync 12/7/2026.**

## What Changes

- **Check-in wait.** The test's `WaitForFreshCheckinAsync` accepts a check-in no earlier than one second before the fake time at which the wait began, instead of one second before the moving clock. While the check-in stays stale for half a second of real time, it moves the fake clock one check-in interval (one second), at most five times per wait, so a loop parked on the fake clock wakes and writes a row that counts however slowly it is written. The real-time ceiling does not change; a worker that never checks in still times out.
- **Regression test.** `CheckinWaitHoldsWhenTheClockMovesDuringACheckin` holds worker-a's `qrtz_scheduler_state` row with `SELECT ... FOR UPDATE`, moves the clock a second so a check-in reads it and blocks (seen through `pg_blocking_pids`), moves it a minute, releases the row, checks that the blocked check-in landed with a time from before the jump, and requires the wait to finish.

No production code, route, schema, dependency, CI, or document changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `modern-dotnet-platform`: gains "Operations Test Check-In Waits Wake A Parked Check-In Loop".

## Impact

- **Tests:** `tests/Grimoire.Server.IntegrationTests/Operations/JobRecoveryPostgreSqlTests.cs` only.
- **Coordination:** `clone-migrated-test-databases` (planned) owns `OperationsHarness.cs`; this change leaves that file alone. `track-and-shorten-validation` (building) owns no file here.
- **Unchanged:** the Operations feature, Quartz configuration, the harness, CI, and the `grimoire-app` project.
